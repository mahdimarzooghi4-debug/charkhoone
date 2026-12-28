import {test} from "node:test";
import assert from "node:assert/strict";
import {createServer} from "node:http";
import {spawn} from "node:child_process";
import {once} from "node:events";
import {setTimeout as sleep} from "node:timers/promises";
test("built admin payout case: exact admin and contract, no body, replay and confirmed history",async()=>{
 const caseId="11111111-1111-4111-8111-111111111111",contract="22222222-2222-4222-8222-222222222222",foreign="33333333-3333-4333-8333-333333333333",requestId="44444444-4444-4444-8444-444444444444";
 const root="/api/v1/admin/contracts/"+contract+"/structured-payouts",casePath="/admin/cases/"+caseId,origin="https://char-khoone.ir";
 const writes=[];let requested=false,paid=false;
 const detail={creditApplicationId:caseId,applicantUserId:foreign,applicationStatus:"DecisionReady",contractId:contract,contractStatus:"Active",bankLoanPlanId:null,bankLoanPlanVersion:null,ownerUserId:null,propertyId:null,verificationRequests:[],creditEligibility:null,bankApproval:null,fundingAllocation:null,fundFreeze:null,tenantContributionFunding:null,recentAuditEvents:[],suggestedOperation:null,updatedAtUtc:"2026-01-01T10:00:00Z"};
 const schedule=()=>({scopeId:contract,items:Array.from({length:24},(_,i)=>({contractMonthNumber:Math.floor(i/2)+1,purpose:i%2?"OwnerPayout":"BankRemittance",dueAtUtc:new Date(Date.UTC(2026,Math.floor(i/2),1)).toISOString(),amountRial:i===1?"0":"101",paidRial:i===0&&paid?"101":"0",requestId:i===0&&requested?requestId:null,confirmedAtUtc:i===0&&paid?"2026-01-02T10:00:00Z":null,canRequest:i===0&&!requested||i===2}))});
 const api=createServer(async(req,res)=>{
  const token=req.headers.authorization,p=req.url;let body=null;
  if(token==="Bearer admin.fixture"){
   if(p==="/api/v1/internal-staff/directories/panel-access")body={mode:"admin"};
   if(p==="/api/v1/pilot/cases/"+caseId)body=detail;
   if(p===root&&req.method==="GET")body=schedule();
   if(p===root+"/1/BankRemittance/request"&&req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;writes.push({p,raw});requested=true;body={id:requestId};}
  }else if(token==="Bearer staff.fixture"){
   if(p==="/api/v1/internal-staff/directories/panel-access")body={mode:"staff",permissions:{canReadBanks:false,canReadOrganizations:false,canReadBrokerages:false},operations:{canReadCaseQueue:true,canReadPaymentQueue:false,canReadUserDirectory:false,canCreateUser:false,canReadCaseDetail:true}};
   if(p==="/api/v1/internal-staff/operations/cases/"+caseId)body=detail;
  }
  res.writeHead(body?200:404,{"content-type":"application/json"});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,"127.0.0.1");await once(api,"listening");
 const probe=createServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");const port=probe.address().port;await new Promise(r=>probe.close(r));
 const base="http://127.0.0.1:"+port;
 const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),env:{...process.env,NODE_ENV:"production",HOSTNAME:"127.0.0.1",PORT:String(port),CHARKHOONE_API_BASE_URL:"http://127.0.0.1:"+api.address().port,CHARKHOONE_ADMIN_PREVIEW_MODE:"false",CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED:"true",CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED:"true",CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ORIGIN:origin,NEXT_TELEMETRY_DISABLED:"1"},stdio:["ignore","pipe","pipe"]});let logs="";
 child.stdout.on("data",d=>logs+=d);child.stderr.on("data",d=>logs+=d);
 const headers={authorization:"Bearer admin.fixture"},staff={authorization:"Bearer staff.fixture"},form={contractId:contract,month:"1",purpose:"BankRemittance",confirm:"yes"};
 const post=(body,h=headers,source=origin,path=casePath)=>fetch(base+path+"/structured-payout-request",{method:"POST",headers:{...h,origin:source},body:new URLSearchParams(body),redirect:"manual"});
 try{
  let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+"/admin/login",{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break;}}catch{}await sleep(500);}assert(ready,logs.slice(-2000));
  const html=await (await fetch(base+casePath,{headers})).text();assert(html.includes("برنامه واریز به مالک و بانک"));assert(html.includes("۱۰۱ ریال"));assert(html.includes("تعهد پرداخت ندارد"));assert.equal((html.match(/>ثبت درخواست واریز<\/button>/g)||[]).length,2);assert(!html.includes('name="amountRial"'));
  assert(!(await (await fetch(base+casePath,{headers:staff})).text()).includes("برنامه واریز به مالک و بانک"));
  assert.equal((await post(form,staff)).status,403);assert.equal((await post(form,{},origin)).status,403);
  assert.equal((await post(form,headers,"https://wrong.invalid")).status,403);
  assert.equal((await post({...form,amountRial:"1"})).status,400);
  assert.equal((await post({...form,contractId:foreign})).status,404);
  assert.equal((await post({...form,purpose:"OwnerPayout"})).status,404);
  assert.equal((await post({...form,month:"12"})).status,404);
  assert.equal((await post(form,headers,origin,"/admin/cases/"+foreign)).status,404);
  assert.equal(writes.length,0);
  const first=await post(form);assert.equal(first.status,303);assert(first.headers.get("location").includes("payoutResult=recorded"));
  assert.equal((await post(form)).status,303);assert.deepEqual(writes,[{p:root+"/1/BankRemittance/request",raw:""}]);
  const pending=await (await fetch(base+casePath,{headers})).text();assert(pending.includes("درخواست ثبت‌شده؛ در انتظار پرداخت"));assert(!pending.includes(">پرداخت تأییدشده<"));
  paid=true;const confirmed=await (await fetch(base+casePath,{headers})).text();assert(confirmed.includes(">پرداخت تأییدشده<"));
 }finally{child.kill();await new Promise(r=>api.close(r));}
});
