import {test} from "node:test";
import assert from "node:assert/strict";
import {createServer} from "node:http";
import {spawn} from "node:child_process";
import {once} from "node:events";
import {setTimeout as sleep} from "node:timers/promises";
test("built bound contribution and admin placement use exact case, allocation and confirmed receipt states",async()=>{
 const app="11111111-1111-4111-8111-111111111111",contract="22222222-2222-4222-8222-222222222222",allocation="33333333-3333-4333-8333-333333333333",brokerage="44444444-4444-4444-8444-444444444444",other="55555555-5555-4555-8555-555555555555",tenantRequest="66666666-6666-4666-8666-666666666666",placementRequest="77777777-7777-4777-8777-777777777777";
 const date="2026-01-01T10:00:00Z",tenantApi="/api/v1/credit-applications/"+app+"/tenant-contribution-payment-request",placementApi="/api/v1/admin/funding-allocations/"+allocation+"/initial-brokerage-placement",origin="https://char-khoone.ir";
 let membershipReady=false,tenantRequested=false,tenantPaid=false,placementRequested=false,placementPaid=false;const writes=[];
 const detail={creditApplicationId:app,applicantUserId:other,applicationStatus:"FundingPending",contractId:contract,contractStatus:"Active",bankLoanPlanId:null,bankLoanPlanVersion:null,ownerUserId:null,propertyId:null,verificationRequests:[],creditEligibility:null,bankApproval:null,fundingAllocation:{id:allocation,contractId:contract,bankId:"fixture-bank",fullDepositEquivalentRial:"201",maximumEligibleLoanRial:"100",bankApprovedLoanRial:"100",tenantContributionRial:"101",updatedAtUtc:date},fundFreeze:null,tenantContributionFunding:null,recentAuditEvents:[],suggestedOperation:null,updatedAtUtc:date};
 const candidate=(admin)=>({allocationId:allocation,contractId:contract,brokerageId:brokerage,amountRial:"101",requestId:admin?(placementRequested?placementRequest:null):(tenantRequested?tenantRequest:null),state:(admin?placementPaid:tenantPaid)?"PaymentConfirmed":(admin?placementRequested:tenantRequested)?"PaymentRequested":"ReadyToRequest"});
 const api=createServer(async(req,res)=>{
  let body=null;const a=req.headers.authorization,p=req.url;
  if(a==="Bearer tenant.fixture"||a==="Bearer owner.fixture"){
   if(p==="/api/v1/mobile/bootstrap")body={userId:other,latestCreditApplication:{creditApplicationId:app,status:"FundingPending",updatedAtUtc:date},contracts:[{contractId:contract,role:a==="Bearer tenant.fixture"?"Tenant":"Owner",status:"Active",monthlyRentRial:"100",updatedAtUtc:date,terms:null}],payments:[]};
   if(a==="Bearer tenant.fixture"&&p==="/api/v1/credit-applications/"+app+"/bound-membership-readiness"&&membershipReady)body={applicationId:app,allocationId:allocation,approvedLoanRial:"100",tenantContributionRial:"101"};
   if(a==="Bearer tenant.fixture"&&p==="/api/v1/mobile/membership/plans?page=1")body={page:1,hasMore:false,items:[{id:other,revision:1,name:"عضویت آزمایشی",uses:2,capRial:"100",feeRial:"10"}]};
   if(a==="Bearer tenant.fixture"&&p==="/api/v1/mobile/membership/purchases?page=1")body={page:1,hasMore:false,usageEnabled:true,items:[{id:brokerage,planId:other,planRevision:1,name:"عضویت آزمایشی",uses:2,capRial:"100",feeRial:"10",capturedAtUtc:date,paidAtUtc:date,status:"Active",usedCount:0,remainingUses:2}]};
   if(a==="Bearer tenant.fixture"&&p===tenantApi){if(req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;writes.push({p,raw});tenantRequested=true;}body=candidate(false);}
  }
  if(a==="Bearer admin.fixture"){
   if(p==="/api/v1/internal-staff/directories/panel-access")body={mode:"admin"};
   if(p==="/api/v1/pilot/cases/"+app)body=detail;
   if(p===placementApi&&tenantPaid){if(req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;writes.push({p,raw});placementRequested=true;}body=candidate(true);}
  }
  if(a==="Bearer staff.fixture"&&p==="/api/v1/internal-staff/directories/panel-access")body={mode:"staff",permissions:{canReadBanks:false,canReadOrganizations:false,canReadBrokerages:false},operations:{canReadCaseQueue:true,canReadPaymentQueue:false,canReadUserDirectory:false,canCreateUser:false,canReadCaseDetail:true}};
  res.writeHead(body?200:404,{"content-type":"application/json"});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,"127.0.0.1");await once(api,"listening");
 const probe=createServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");const port=probe.address().port;await new Promise(r=>probe.close(r));
 const base="http://127.0.0.1:"+port,tenantPage="/user/receive-pay?contractId="+contract,tenantPost="/user/receive-pay/bound-contribution-request",adminPage="/admin/cases/"+app,adminPost=adminPage+"/bound-placement-request";
 const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),env:{...process.env,NODE_ENV:"production",HOSTNAME:"127.0.0.1",PORT:String(port),CHARKHOONE_API_BASE_URL:"http://127.0.0.1:"+api.address().port,CHARKHOONE_ADMIN_PREVIEW_MODE:"false",CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED:"true",CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED:"true",CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED:"true",CHARKHOONE_BOUND_CONTRIBUTION_WEB_ORIGIN:origin,NEXT_TELEMETRY_DISABLED:"1"},stdio:["ignore","pipe","pipe"]});let logs="";
 child.stdout.on("data",d=>logs+=d);child.stderr.on("data",d=>logs+=d);
 const th={"x-forwarded-access-token":"tenant.fixture"},oh={"x-forwarded-access-token":"owner.fixture"},ah={authorization:"Bearer admin.fixture"},staff={authorization:"Bearer staff.fixture"};
 const tenantForm={applicationId:app,contractId:contract,allocationId:allocation,confirm:"yes"},adminForm={contractId:contract,allocationId:allocation,confirm:"yes"};
 const post=(path,body,h,source=origin)=>fetch(base+path,{method:"POST",headers:{...h,origin:source},body:new URLSearchParams(body),redirect:"manual"}),html=async(path,h)=>(await fetch(base+path,{headers:h})).text();
 try{
  let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+"/admin/login",{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break;}}catch{}await sleep(500);}assert(ready,logs.slice(-2000));
  const memberPage="/user/contracts/register/plans/membership";
  const memberUnavailable=await html(memberPage,th);assert(!memberUnavailable.includes(">ثبت استفاده از عضویت</button>"));assert(!memberUnavailable.includes(">انتخاب طرح عضویت</button>"));
  membershipReady=true;const memberReady=await html(memberPage,th);assert(memberReady.includes(">ثبت استفاده از عضویت</button>"));assert(memberReady.includes(">انتخاب طرح عضویت</button>"));
  const first=await html(tenantPage,th);assert(first.includes("پرداخت آورده مستأجر"));assert(first.includes("۱۰۱ ریال"));assert(first.includes("ثبت درخواست پرداخت آورده"));assert(!first.includes('name="amountRial"'));
  assert(!(await html(tenantPage,oh)).includes("ثبت درخواست پرداخت آورده"));assert(!(await html(adminPage,ah)).includes("ثبت درخواست واریز به کارگزاری"));
  assert.equal((await post(tenantPost,tenantForm,th,"https://wrong.invalid")).status,403);assert.equal((await post(tenantPost,{...tenantForm,amountRial:"1"},th)).status,400);
  assert.equal((await post(tenantPost,{...tenantForm,applicationId:other},th)).status,404);assert.equal((await post(tenantPost,{...tenantForm,allocationId:other},th)).status,404);assert.equal((await post(tenantPost,tenantForm,oh)).status,404);
  assert.equal((await post(adminPost,adminForm,staff)).status,403);assert.equal((await post(adminPost,adminForm,ah)).status,404);assert.equal(writes.length,0);
  assert.equal((await post(tenantPost,tenantForm,th)).status,303);assert.equal((await post(tenantPost,tenantForm,th)).status,303);
  assert((await html(tenantPage,th)).includes("درخواست ثبت‌شده؛ در انتظار پرداخت"));assert(!(await html(tenantPage,th)).includes(">پرداخت تأییدشده<"));
  tenantPaid=true;
  assert((await html(tenantPage,th)).includes(">پرداخت تأییدشده<"));assert((await html(adminPage,ah)).includes("ثبت درخواست واریز به کارگزاری"));
  assert.equal((await post(adminPost,adminForm,ah,"https://wrong.invalid")).status,403);assert.equal((await post(adminPost,{...adminForm,allocationId:other},ah)).status,404);assert.equal((await post(adminPost,{...adminForm,amountRial:"1"},ah)).status,400);
  assert.equal((await post(adminPost,adminForm,ah)).status,303);assert.equal((await post(adminPost,adminForm,ah)).status,303);
  assert((await html(adminPage,ah)).includes("درخواست ثبت‌شده؛ در انتظار پرداخت"));assert(!(await html(adminPage,ah)).includes(">پرداخت تأییدشده<"));
  placementPaid=true;assert((await html(adminPage,ah)).includes(">پرداخت تأییدشده<"));
  assert.deepEqual(writes,[{p:tenantApi,raw:""},{p:placementApi,raw:""}]);
 }finally{child.kill();await new Promise(r=>api.close(r));}
});
