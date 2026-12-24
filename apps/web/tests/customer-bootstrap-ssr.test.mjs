import { test } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { setTimeout as sleep } from "node:timers/promises";

// Actual standalone Next build, a strictly loopback HTTP fixture at the API boundary.
// These tokens exist only inside this test. Production validation is never mocked.
test("built customer home uses gateway header, distinguishes failures, and never loops to login", async () => {
  const calls = [];
  const api = createServer((request,response) => {
    const auth = request.headers.authorization;
    calls.push({path:request.url,auth});
    response.setHeader("content-type","application/json");
    response.setHeader("x-trace-id","b".repeat(32));
    let status=401,payload={};
    if(auth==="Bearer fixture.ready"){status=200;payload={userId:"11111111-1111-4111-8111-111111111111",latestCreditApplication:null,contracts:[],payments:[]};}
    if(auth==="Bearer fixture.new"){status=403;payload={code:"local_user_not_found"};}
    if(auth==="Bearer fixture.forbidden"){status=403;payload={code:"other"};}
    if(auth==="Bearer fixture.unavailable"){status=503;}
    response.writeHead(status);response.end(JSON.stringify(payload));
  });
  api.listen(0,"127.0.0.1");await once(api,"listening");
  const probe=createServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");
  const port=probe.address().port;await new Promise(resolve=>probe.close(resolve));
  const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),
    env:{...process.env,PORT:String(port),HOSTNAME:"127.0.0.1",CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED:"true",
      CHARKHOONE_API_BASE_URL:`http://127.0.0.1:${api.address().port}`},stdio:["ignore","pipe","pipe"]});
  let logs="";
  for(const s of [child.stdout,child.stderr])s.on("data",b=>{if(logs.length<200000)logs+=b.toString();});
  const base=`http://127.0.0.1:${port}`;
  try{
    let ready=false;
    for(let i=0;i<60;i++){try{if((await fetch(base+"/login")).ok){ready=true;break;}}catch{}await sleep(250);}
    assert(ready,"standalone fixture failed to start");
    for(const [token,expected] of [
      [null,"نشست شما برای ورود به پنل پذیرفته نشد"],
      ["fixture.unauthorized","نشست شما برای ورود به پنل پذیرفته نشد"],
      ["fixture.forbidden","دسترسی به حساب مجاز نیست"],
      ["fixture.new","در حال آماده‌سازی حساب کاربری"],
      ["fixture.unavailable","اطلاعات حساب در حال حاضر در دسترس نیست"],
      ["fixture.ready","قراردادهای اخیر"],
    ]){
      const response=await fetch(base+"/user/home",{redirect:"manual",headers:token?{"x-forwarded-access-token":token}:{"authorization":"Bearer fixture.forged"}});
      assert.equal(response.status,200);
      assert.equal(response.headers.get("location"),null);
      const html=await response.text();
      assert(html.includes(expected),expected);
      if(token!=="fixture.ready")assert(!html.includes("قراردادهای اخیر"));
      assert(!html.includes("fixture.forged"));
    }
    assert.equal(calls.filter(c=>c.path==="/api/v1/mobile/bootstrap").length,5);
    assert(calls.every(c=>c.auth!=="Bearer fixture.forged"));
    assert(!logs.includes("fixture.ready")&&!logs.includes("fixture.unauthorized")&&!logs.includes("fixture.forged"));
    assert(logs.includes('"result":"unauthorized"')&&logs.includes('"result":"activation_required"'));
    const direct=await fetch(base+"/customer-panel/account",{redirect:"manual"});assert.equal(direct.status,404);
  }finally{child.kill();await new Promise(resolve=>api.close(resolve));}
});
