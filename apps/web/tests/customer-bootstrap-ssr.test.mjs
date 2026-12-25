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
  const tenantId="22222222-2222-4222-8222-222222222222",ownerId="33333333-3333-4333-8333-333333333333";
  const stamp="2026-12-24T12:00:00Z";
  const api = createServer((request,response) => {
    const auth = request.headers.authorization;
    calls.push({path:request.url,auth});
    response.setHeader("content-type","application/json");
    response.setHeader("x-trace-id","b".repeat(32));
    let status=401,payload={};
    if(auth==="Bearer fixture.ready"){status=200;payload={userId:"11111111-1111-4111-8111-111111111111",latestCreditApplication:null,contracts:[],payments:[]};}
    if(auth==="Bearer fixture.ready"&&request.url==="/api/v1/customer/financial-activity?page=1"){status=200;payload={page:1,pageSize:25,hasMore:false,items:[]};}
    if(auth==="Bearer fixture.ready"&&request.url==="/api/v1/mobile/membership/purchases?page=1"){status=200;payload={page:1,hasMore:false,items:[],usageEnabled:false};}
    if(auth==="Bearer fixture.ready"&&request.url==="/api/v1/customer/properties?page=1"){status=200;payload={page:1,pageSize:20,hasMore:false,items:[]};}
    if(auth==="Bearer fixture.ready"&&request.url==="/api/v1/customer/contract-registration"){status=200;payload={application:null,identityVerified:false,phoneVerified:true,canCreateDraft:true,canVerifyIdentity:false,canLookupContract:false,registrationStatus:"NoApplication",contractId:null};}
    if(auth==="Bearer fixture.ready"&&request.url==="/api/v1/mobile/account"){status=200;payload={preferredName:null};}
    if(auth==="Bearer fixture.ready"&&request.url==="/api/v1/mobile/account/national-id"){status=200;payload={saved:true,nationalIdMasked:"••••••7891",verified:false,canSave:true};}
    if(auth==="Bearer fixture.rows"&&request.url==="/api/v1/mobile/bootstrap"){
      status=200;payload={userId:"11111111-1111-4111-8111-111111111111",latestCreditApplication:null, payments:[],contracts:[
        {contractId:tenantId,role:"Tenant",status:"Active",monthlyRentRial:"1000",updatedAtUtc:stamp,terms:null},
        {contractId:ownerId,role:"Owner",status:"Settled",monthlyRentRial:"2000",updatedAtUtc:stamp,terms:null}]};
    }
    if(auth==="Bearer fixture.rows"&&request.url==="/api/v1/customer/financial-activity?page=1"){
      status=200;payload={page:1,pageSize:25,hasMore:false,items:[
        {paymentInstructionId:"44444444-4444-4444-8444-444444444444",contractId:tenantId,contractMonthNumber:1,role:"Tenant",kind:"BankInterest",dueAtUtc:stamp,amountRial:"10000",status:"Succeeded",updatedAtUtc:stamp,requiresReconciliation:false},
        {paymentInstructionId:"55555555-5555-4555-8555-555555555555",contractId:ownerId,contractMonthNumber:1,role:"Owner",kind:"OwnerPayment",dueAtUtc:stamp,amountRial:"20000",status:"Unknown",updatedAtUtc:stamp,requiresReconciliation:true}]};
    }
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
      if(token==="fixture.ready") assert(html.includes('aria-label="دسترسی سریع حساب"'));
      if(token==="fixture.ready") {
        assert.match(html,/stroke="currentColor" stroke-width="1.8"/);
        assert.equal((html.match(/d="m15 6-6 6 6 6"/g)??[]).length,8,"every live shortcut has a left-facing SVG chevron");
      }
      if(token==="fixture.ready") for(const href of ["/user/calculator","/user/properties","/user/contracts/register","/user/receive-pay","/user/contracts/register/plans/membership"]) assert(html.includes('href="'+href+'"'),href);
      assert(!html.includes("fixture.forged"));
    }
    for(const [path,expected] of [["/user/calculator","برآورد شرایط تأمین مالی"],["/user/properties","هنوز ملک مرتبطی ثبت نشده است"],["/user/contracts","قراردادها"],["/user/contracts/register","ثبت قرارداد"],["/user/contracts/register/plans","طرح‌های تأمین مالی"],["/user/contracts/register/plans/membership","عضویت چارخونه"],["/user/contracts/register/credit-verification","اعتبارسنجی"],["/user/account","حساب من"],["/user/receive-pay","دریافت و پرداخت"]]){
      const response=await fetch(base+path,{redirect:"manual",headers:{"x-forwarded-access-token":"fixture.ready"}});
      assert.equal(response.status,200,path);assert.equal(response.headers.get("location"),null,path);
      const html=await response.text();assert(html.includes(expected),path+": "+expected);
      assert(!html.includes("سعادت‌آباد")&&!html.includes("علی رضایی"));
      for(const technical of ["همه مبالغ در بک‌اند", "وضعیت‌ها از سامانه مالی خوانده می‌شوند", "وضعیت ثبت‌شده: "]) assert(!html.includes(technical),path+": developer text shown");
      if(path==="/user/account") {
        assert(html.includes('href="/terms?from=account"'));
        assert(html.includes('href="/privacy?from=account"'));
        // A saved national ID starts in a masked, non-editing summary. The name
        // is not yet set in this fixture and therefore its editor is visible.
        assert(!html.includes('name="nationalId"')&&html.includes("ویرایش کد ملی"));
        assert(html.includes('name="photo"')&&html.includes('name="preferredName"'));
        assert(html.includes('dir="ltr">••••••۷۸۹۱'));
        assert(html.includes('••••••۷۸۹۱')&&html.includes('هنوز تأیید نشده'));
        assert(!html.includes('خلاصه حساب')&&!html.includes('اعلان‌های حساب')&&!html.includes('طرح‌ها و عضویت‌های من'));
      }
      if(path==="/user/contracts/register") {
        assert(html.includes('aria-label="وضعیت تطبیق هویت و ثبت قرارداد"'));
        assert(html.includes('scope="row">تطبیق شماره موبایل و کد ملی'));
        assert(html.includes('scope="row">وضعیت ثبت رسمی'));
        assert(html.includes("تأیید نشده")&&html.includes("درخواستی برای این حساب ثبت نشده است"));
        assert(html.includes("هنوز برای بررسی بانک ارسال نشده است"));
        assert(html.includes("ثبت قطعی پس از تطبیق شماره موبایل و کد ملی و بررسی رسمی خودنویس توسط کارشناس بانک انجام می‌شود"));
      }
    }
    for(const legal of ["/terms","/privacy"]){
      for(const [suffix,backHref,backLabel] of [
        ["","/","بازگشت به صفحه اصلی"],
        ["?from=account","/user/account","بازگشت به حساب من"],
        ["?from=https%3A%2F%2Fexample.invalid","/","بازگشت به صفحه اصلی"],
        ["?from=account&from=https%3A%2F%2Fexample.invalid","/","بازگشت به صفحه اصلی"],
      ]){
        const legalResponse=await fetch(base+legal+suffix,{redirect:"manual"});
        assert.equal(legalResponse.status,200);
        const legalHtml=await legalResponse.text();
        assert(legalHtml.includes('class="ch-legal-header__back" href="'+backHref+'">'+backLabel+'</a>'));
      }
    }
    assert.equal(calls.filter(c=>c.path==="/api/v1/mobile/bootstrap").length,14);
    const rowsHeaders={"x-forwarded-access-token":"fixture.rows"};
    const filtered=await fetch(base+"/user/contracts?role=Owner",{headers:rowsHeaders,redirect:"manual"});
    assert.equal(filtered.status,200);const filteredHtml=await filtered.text();
    assert(filteredHtml.includes('href="/user/receive-pay?contractId='+ownerId+'"'));
    assert(!filteredHtml.includes('href="/user/receive-pay?contractId='+tenantId+'"'));
    assert(filteredHtml.includes('دریافت Excel')&&filteredHtml.includes('چاپ / ذخیره PDF'));
    assert(!filteredHtml.includes(tenantId), 'filtered report must not serialize other rows');
    const activity=await fetch(base+"/user/receive-pay",{headers:rowsHeaders,redirect:"manual"});assert.equal(activity.status,200);
    const activityHtml=await activity.text();assert(activityHtml.includes("<table")&&activityHtml.includes(tenantId)&&activityHtml.includes(ownerId)&&activityHtml.includes("نیازمند تطبیق مالی")&&activityHtml.includes("دریافت Excel"));
    assert(calls.every(c=>c.auth!=="Bearer fixture.forged"));
    assert(!logs.includes("fixture.ready")&&!logs.includes("fixture.unauthorized")&&!logs.includes("fixture.forged"));
    assert(logs.includes('"result":"unauthorized"')&&logs.includes('"result":"activation_required"'));
    const direct=await fetch(base+"/customer-panel/account",{redirect:"manual"});assert.equal(direct.status,404);
  }finally{child.kill();await new Promise(resolve=>api.close(resolve));}
});
