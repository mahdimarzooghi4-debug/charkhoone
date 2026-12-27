import {test} from "node:test";
import assert from "node:assert/strict";
import {createServer as httpServer} from "node:http";
import {createServer as httpsServer} from "node:https";
import {spawn,execFileSync} from "node:child_process";
import {mkdtempSync,readFileSync,rmSync} from "node:fs";
import {tmpdir} from "node:os";
import {join} from "node:path";
import {once} from "node:events";
import {setTimeout as sleep} from "node:timers/promises";

test("built tenant and organization show exact shares, request due month with no API body, never treat request as payment",async()=>{
 const tmp=mkdtempSync(join(tmpdir(),"ck-structured-collection-ssr-")),key=join(tmp,"key.pem"),cert=join(tmp,"cert.pem");
 execFileSync("openssl",["req","-x509","-newkey","rsa:2048","-sha256","-nodes","-days","1","-subj","/CN=127.0.0.1","-addext","subjectAltName=IP:127.0.0.1","-keyout",key,"-out",cert],{stdio:"ignore"});
 const contract="11111111-1111-4111-8111-111111111111",org="22222222-2222-4222-8222-222222222222",consent="33333333-3333-4333-8333-333333333333",tenantRequest="44444444-4444-4444-8444-444444444444",orgRequest="55555555-5555-4555-8555-555555555555",foreign="66666666-6666-4666-8666-666666666666";
 const tenantRoot="/api/v1/contracts/"+contract+"/structured-collections",orgRoot="/api/v1/partners/organizations/"+org+"/cases/"+consent+"/structured-collections";
 const ownerRoot="/api/v1/contracts/"+foreign+"/structured-collections";
 const writes=[];let tenantRequested=false,orgRequested=false,tenantPaid=false,orgPaid=false;
 const schedule=(isTenant)=>{
   const requested=isTenant?tenantRequested:orgRequested,paid=isTenant?tenantPaid:orgPaid,amount=isTenant?"100":"101";
   return {scopeId:isTenant?contract:consent,items:Array.from({length:12},(_,i)=>({contractMonthNumber:i+1,dueAtUtc:new Date(Date.UTC(2026,i,1)).toISOString(),
     amountRial:i===1?"0":amount,requestId:i===0&&requested?(isTenant?tenantRequest:orgRequest):null,
     paidRial:i===0&&paid?amount:"0",confirmedAtUtc:i===0&&paid?"2026-01-02T10:00:00Z":null,canRequest:i===0&&!requested||i===2&&paid}))};
 };
 const api=httpsServer({key:readFileSync(key),cert:readFileSync(cert)},async(req,res)=>{
   const a=req.headers.authorization,p=req.url;let body=null,status=404;
   if(a==="Bearer tenant.token"){
     if(p==="/api/v1/mobile/bootstrap"){body={userId:foreign,latestCreditApplication:null,contracts:[{contractId:contract,role:"Tenant",status:"Active",monthlyRentRial:"100",updatedAtUtc:"2026-01-01T10:00:00Z",terms:null}],payments:[]};}
     if(p===tenantRoot&&req.method==="GET")body=schedule(true);
     if(p===tenantRoot+"/1/request"&&req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;writes.push({path:p,body:raw,actor:a});tenantRequested=true;body={id:tenantRequest};}
   }else if(a==="Bearer org.token"){
     if(p==="/api/v1/partners/organizations/"+org+"/overview?page=1")body={organization:{id:org,name:"سازمان آزمایشی",partnerCode:3000001},plans:{page:1,pageSize:25,hasMore:false,items:[]},casesAvailable:false};
     if(p===orgRoot&&req.method==="GET")body=schedule(false);
     if(p===orgRoot+"/1/request"&&req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;writes.push({path:p,body:raw,actor:a});orgRequested=true;body={id:orgRequest};}
   }else if(a==="Bearer owner.token"&&p==="/api/v1/mobile/bootstrap")body={userId:foreign,latestCreditApplication:null,contracts:[{contractId:foreign,role:"Owner",status:"Active",monthlyRentRial:"100",updatedAtUtc:"2026-01-01T10:00:00Z",terms:null}],payments:[]};
   if(body!==null)status=200;
   res.writeHead(status,{"content-type":"application/json"});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,"127.0.0.1");await once(api,"listening");
 const probe=httpServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");const port=probe.address().port;await new Promise(r=>probe.close(r));
 const base="http://127.0.0.1:"+port,origin="https://char-khoone.ir";
 const env={...process.env,NODE_ENV:"production",HOSTNAME:"127.0.0.1",PORT:String(port),NODE_EXTRA_CA_CERTS:cert,
   CHARKHOONE_API_BASE_URL:"https://127.0.0.1:"+api.address().port,CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED:"true",
   CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ENABLED:"true",CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ORIGIN:origin,
   CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED:"true",CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED:"true",NEXT_TELEMETRY_DISABLED:"1"};
 const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),env,stdio:["ignore","pipe","pipe"]});let logs="";
 child.stdout.on("data",d=>logs+=d);child.stderr.on("data",d=>logs+=d);
 let ready=false;
 try{
  for(let i=0;i<60;i++){try{const r=await fetch(base+"/login",{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break;}}catch{}await sleep(500);}
  assert(ready,logs.slice(-2000));
  const tenantPage="/user/receive-pay?contractId="+contract,tenantPost="/user/receive-pay/structured-collection-request";
  const orgPage="/partner/organization/"+org+"/cases/"+consent+"/collections",orgPost=orgPage+"/request";
  const th={"x-forwarded-access-token":"tenant.token"},oh={"x-forwarded-access-token":"org.token"};
  const post=(path,body,h,source=origin)=>fetch(base+path,{method:"POST",headers:{...h,origin:source},body:new URLSearchParams(body),redirect:"manual"});
  for(const [path,h,label,money] of [[tenantPage,th,"سهم مستأجر","۱۰ تومان"],[orgPage,oh,"سهم سازمان","۱۰۱ ریال"]]){
    const r=await fetch(base+path,{headers:h});assert.equal(r.status,200,path);const html=await r.text();
    for(const text of ["برنامه پرداخت ماهانه",label,money,"سهم پرداخت ندارد","ثبت درخواست پرداخت"])assert(html.includes(text),text);
    assert.equal((html.match(/>ثبت درخواست پرداخت<\/button>/g)||[]).length,1);assert(!html.includes('name="amountRial"'));
    assert(!html.includes("tenant.token")&&!html.includes("org.token"));
  }
  const owner=await fetch(base+"/user/receive-pay?contractId="+foreign,{headers:{"x-forwarded-access-token":"owner.token"}});
  assert(!(await owner.text()).includes("برنامه پرداخت ماهانه"));
  assert.equal((await fetch(base+"/partner/organization/"+org+"/cases/"+foreign+"/collections",{headers:oh})).status,404);
  const t={contractId:contract,month:"1",confirm:"yes"},o={month:"1",confirm:"yes"};
  assert.equal((await post(tenantPost,t,th,"https://wrong.example.invalid")).status,403);
  assert.equal((await post(orgPost,o,oh,"https://wrong.example.invalid")).status,403);
  assert.equal((await post(tenantPost,{...t,amountRial:"1"},th)).status,400);
  assert.equal((await post(orgPost,{...o,amountRial:"1"},oh)).status,400);
  assert.equal((await post(tenantPost,{...t,month:"3"},th)).status,404);
  assert.equal((await post(orgPost,{...o,month:"2"},oh)).status,404);
  assert.equal((await post(tenantPost,{...t,contractId:foreign},th)).status,404);
  assert.equal((await post(orgPost,o,{authorization:"Bearer org.token"})).status,404);
  assert.equal(writes.length,0);
  for(const [path,body,h] of [[tenantPost,t,th],[orgPost,o,oh]]){
    const r=await post(path,body,h);assert.equal(r.status,303);assert(r.headers.get("location").includes("collectionResult=recorded"));
    const replay=await post(path,body,h);assert.equal(replay.status,303);
  }
  assert.deepEqual(writes,[{path:tenantRoot+"/1/request",body:"",actor:"Bearer tenant.token"},{path:orgRoot+"/1/request",body:"",actor:"Bearer org.token"}]);
  for(const [path,h] of [[tenantPage,th],[orgPage,oh]]){
    const r=await fetch(base+path,{headers:h});const html=await r.text();assert(html.includes("درخواست ثبت‌شده؛ در انتظار پرداخت"));assert(!html.includes(">پرداخت تأییدشده<"));assert(!html.includes(">ثبت درخواست پرداخت</button>"));
  }
  tenantPaid=true;orgPaid=true;
  for(const [path,h] of [[tenantPage,th],[orgPage,oh]]){
    const html=await (await fetch(base+path,{headers:h})).text();
    assert(html.includes(">پرداخت تأییدشده<"));assert(html.includes('name="month" value="3"'));assert(html.includes(">ثبت درخواست پرداخت</button>"));
  }
 }finally{child.kill();await new Promise(r=>api.close(r));rmSync(tmp,{recursive:true,force:true});}
});
