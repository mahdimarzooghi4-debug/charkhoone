import {test} from 'node:test';
import assert from 'node:assert/strict';
import {createServer as httpServer} from 'node:http';
import {createServer as httpsServer} from 'node:https';
import {spawn,execFileSync} from 'node:child_process';
import {mkdtempSync,readFileSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {once} from 'node:events';
import {setTimeout as sleep} from 'node:timers/promises';

test('built, scoped partner dashboards preserve tables and cards with actual fixture-backed read models, never public samples',async()=>{
 const dir=mkdtempSync(join(tmpdir(),'ck-partner-ssr-'));
 const key=join(dir,'key.pem'),cert=join(dir,'cert.pem');
 execFileSync('openssl',['req','-x509','-newkey','rsa:2048','-sha256','-nodes','-days','1','-subj','/CN=127.0.0.1','-addext','subjectAltName=IP:127.0.0.1','-keyout',key,'-out',cert],{stdio:'ignore'});
 const bankToken='fixture.'+Buffer.from(JSON.stringify({given_name:'مدیر',family_name:'آزمایشی',preferred_username:'banktest'})).toString('base64url')+'.fixture';
 const id='11111111-1111-4111-8111-111111111111',foreign='22222222-2222-4222-8222-222222222222',reference='33333333-3333-4333-8333-333333333333';
 const planWrites=[],shareWrites=[];let staffGranted=false,brokerStaffGranted=false,orgStaffGranted=false,fundingGranted=false,fundingDuplicate=false,rosterGranted=false,shareGranted=false;
 const api=httpsServer({key:readFileSync(key),cert:readFileSync(cert)},async(req,res)=>{
  const a=req.headers.authorization,p=req.url;let body=null;
  if(a==='Bearer '+bankToken){
   if(p===`/api/v1/partners/banks/${id}/plan-authoring?page=1`)body={partnerId:id,bankName:'Owned Bank',page:1,hasMoreDrafts:false,hasMoreSources:false,canPublish:true,termMonths:12,drafts:[{id:reference,planId:reference,version:'v1',sourceVersionId:null,title:'Draft plan',interestTerms:'Exact terms',createdAtUtc:'2026-12-25T00:00:00Z',publishedAtUtc:null}],publishedPlans:[{id:foreign,title:'Published plan',interestTerms:'Original terms',version:'v1'}]};
   if(p===`/api/v1/partners/banks/${id}/plan-authoring/draft/${reference}/publish`&&req.method==='POST'){let raw='';for await(const chunk of req)raw+=chunk;planWrites.push(JSON.parse(raw));res.writeHead(204);res.end();return;}
   if(staffGranted&&p===`/api/v1/partners/banks/${id}/staff-nominations/workspace?page=1`)body={partnerId:id,canList:true,canNominate:false,canCancel:false,items:[],page:1,pageSize:25,hasMore:false,nominationCandidatesAvailable:false};
   if(fundingGranted&&(p===`/api/v1/partners/banks/${id}/funding-evidence?targetPage=1&historyPage=1`||p===`/api/v1/partners/banks/${id}/funding-evidence?targetPage=1&historyPage=2`)){
     const page=p.endsWith('=2')?2:1, item={id:page===1?reference:foreign,bankReference:page===1?'RECEIPT-ONE':'RECEIPT-TWO',amountRial:page===1?'10000':'10001',paidAtUtc:'2026-12-25T02:00:00Z',createdAtUtc:'2026-12-25T03:00:00Z',status:'PendingReconciliation'};
     body={partnerId:id,bankName:'Owned Bank',targetPage:1,historyPage:page,pageSize:20,targetsHasMore:false,historyHasMore:page===1,targets:[],items:fundingDuplicate?[item,item]:[item]};
   }
   if(p==='/api/v1/partners/banks/accessible')body=[{partnerId:id,bankId:'test-bank',bankName:'Owned Bank'}];
   if(p===`/api/v1/partners/banks/${id}/read-summary?page=1&pageSize=20`)body={partnerId:id,bankId:'test-bank',bankName:'Owned Bank',page:1,pageSize:20,hasMore:false,items:[{planId:foreign,version:'v1',title:'Bank plan',scope:'Public',status:'Published',interestTerms:'Terms',termMonths:12,applications:[]}]};
   if(p===`/api/v1/partners/banks/${id}/request-references?page=1&pageSize=20`)body={partnerId:id,bankId:'test-bank',bankName:'Owned Bank',page:1,pageSize:20,hasMore:false,items:[{applicationId:reference,planId:foreign,version:'v1',planTitle:'Bank plan',status:'BankApprovalPending',createdAtUtc:'2026-12-25T00:00:00Z'}]};
  }else if(a==='Bearer bank.multi'&&p==='/api/v1/partners/banks/accessible'){
   body=[{partnerId:id,bankId:'test-bank',bankName:'Owned Bank'},{partnerId:foreign,bankId:'second-bank',bankName:'Second Bank'}];
  }else if(a==='Bearer bank.none'&&p==='/api/v1/partners/banks/accessible'){
   body=[];
  }else if(a==='Bearer broker.multi'&&p==='/api/v1/brokerages/own?page=1'){
   body={page:1,hasMore:false,items:[{brokerageId:id,name:'Owned Brokerage'},{brokerageId:foreign,name:'Second Brokerage'}]};
  }else if(a==='Bearer broker.token'){
   if(p==='/api/v1/brokerages/own?page=1')body={page:1,hasMore:false,items:[{brokerageId:id,name:'Owned Brokerage'}]};
   if(brokerStaffGranted&&p===`/api/v1/brokerages/${id}/staff`)body=[];
   if(p===`/api/v1/brokerages/${id}/overview`)body={brokerageId:id,name:'Owned Brokerage',staffCount:1,activeStaffCount:1,activeManagerCount:1,agreementReadAvailable:true};
   if(shareGranted&&p===`/api/v1/brokerages/${id}/platform-revenue/${foreign}/payment-request`&&req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;shareWrites.push(raw);body={id:foreign};}
   if(shareGranted&&p===`/api/v1/brokerages/${id}/platform-revenue`)body={brokerageId:id,persianYear:1405,persianMonth:10,hasMore:false,agreements:[{id:reference,contractReference:'قرارداد همکاری آزمایشی',ratePercent:'2.5'}],items:[{id:foreign,agreementId:reference,contractReference:'قرارداد همکاری آزمایشی',persianYear:1405,persianMonth:8,amountRial:'60000000',declaredByAdmin:true,paymentRequested:false,confirmedAtUtc:null}]};
   if(p===`/api/v1/brokerages/${id}/agreements?page=1`)body={brokerageId:id,name:'Owned Brokerage',page:1,hasMore:false,items:[{agreementId:reference,contractReference:'Exact recorded agreement',ratePercent:'2.5000',startsOn:'2026-12-25',endsOn:null}]};
  }else if(a==='Bearer org.none'&&p==='/api/v1/partners/organizations/accessible'){
   body=[];
  }else if(a==='Bearer org.token'){
   if(p==='/api/v1/partners/organizations/accessible')body=[{id,name:'Owned Organization',partnerCode:3000001}];
   if(orgStaffGranted&&p===`/api/v1/partners/organizations/${id}/staff-nominations/workspace?page=1`)body={partnerId:id,canList:true,canNominate:false,canCancel:false,items:[],page:1,pageSize:25,hasMore:false,nominationCandidatesAvailable:false};
   if(rosterGranted&&p===`/api/v1/partners/organizations/${id}/beneficiaries?page=1`)body={organizationId:id,page:1,pageSize:25,hasMore:false,canAdd:true,items:[]};
   if(p===`/api/v1/partners/organizations/${id}/overview?page=1`)body={organization:{id,name:'Owned Organization',partnerCode:3000001},plans:{items:[{id:reference,bankName:'Owned Bank',title:'Exact organization plan',version:'v1',termMonths:12,interestTerms:'Terms'}],page:1,pageSize:25,hasMore:false},casesAvailable:false};
  }
  res.writeHead(body===null?404:200,{'content-type':'application/json'});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,'127.0.0.1');await once(api,'listening');
 const probe=httpServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');const port=probe.address().port;await new Promise(r=>probe.close(r));const base='http://127.0.0.1:'+port;
 const env={...process.env,NODE_ENV:'production',HOSTNAME:'127.0.0.1',PORT:String(port),NODE_EXTRA_CA_CERTS:cert,CHARKHOONE_API_BASE_URL:'https://127.0.0.1:'+api.address().port,CHARKHOONE_BANK_WEB_INGRESS_ENABLED:'true',CHARKHOONE_BANK_READ_WEB_ENABLED:'true',CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED:'true',CHARKHOONE_DELEGATED_STAFF_WEB_ORIGIN:'https://bank.example.invalid',CHARKHOONE_BANK_PLAN_AUTHORING_WEB_ENABLED:'true',CHARKHOONE_BANK_PLAN_AUTHORING_ORIGIN:'https://bank.example.invalid',CHARKHOONE_BANK_FUNDING_EVIDENCE_WEB_ENABLED:'true',CHARKHOONE_BANK_REQUEST_REFERENCES_WEB_ENABLED:'true',CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED:'true',CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED:'true',CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED:'true',CHARKHOONE_BROKERAGE_AGREEMENTS_WEB_ENABLED:'true',CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED:'true',CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED:'true',CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED:'true',CHARKHOONE_BROKERAGE_PLATFORM_REVENUE_WEB_ENABLED:'true',NEXT_TELEMETRY_DISABLED:'1'};
 const child=spawn(process.execPath,['.next/standalone/server.js'],{cwd:process.cwd(),env,stdio:['ignore','pipe','pipe']});let logs='';child.stdout.on('data',d=>logs+=d);child.stderr.on('data',d=>logs+=d);
 try{
  let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+'/login',{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break}}catch{}await sleep(500)}assert(ready,logs.slice(-2000));
  const single=await fetch(base+'/partner/bank',{headers:{'x-forwarded-access-token':bankToken},redirect:'manual'});assert.equal(single.status,307);assert.equal(single.headers.get('location'),'/partner/bank/'+id+'/summary');
  const authoring='/partner/bank/'+id+'/plan-authoring', bankHeaders={'x-forwarded-access-token':bankToken};
  const bankReceive='/partner/bank/'+id+'/receive-pay';
  const unavailableReceipt=await (await fetch(base+bankReceive,{headers:bankHeaders})).text();
  assert(unavailableReceipt.includes('سوابق پرداخت تأییدشده در دسترس نیست.'));
  assert(!unavailableReceipt.includes('RECEIPT-ONE'));
  fundingGranted=true;
  const receiptPage=await fetch(base+bankReceive,{headers:bankHeaders});
  assert.equal(receiptPage.status,200);
  const receiptHtml=await receiptPage.text();
  assert(receiptHtml.includes('رسیدهای ارسالی بانک'));
  assert(receiptHtml.includes('RECEIPT-ONE'));
  assert(receiptHtml.includes('۱٬۰۰۰ تومان'));
  assert(receiptHtml.includes('در انتظار بررسی مالی'));
  assert(receiptHtml.includes('سوابق پرداخت تأییدشده در دسترس نیست.'));
  assert(receiptHtml.includes('historyPage=2'));
  assert(!receiptHtml.includes('RECEIPT-TWO'));
  const nextReceipt=await (await fetch(base+bankReceive+'?historyPage=2',{headers:bankHeaders})).text();
  assert(nextReceipt.includes('RECEIPT-TWO'));
  assert(nextReceipt.includes('۱۰٬۰۰۱ ریال'));
  assert(!nextReceipt.includes('RECEIPT-ONE'));
  fundingDuplicate=true;
  const duplicateReceipt=await (await fetch(base+bankReceive,{headers:bankHeaders})).text();
  assert(!duplicateReceipt.includes('RECEIPT-ONE'));
  fundingDuplicate=false;fundingGranted=false;
  assert.equal((await fetch(base+bankReceive,{headers:{authorization:'Bearer '+bankToken}})).status,404);
  const authored=await fetch(base+authoring,{headers:bankHeaders});assert.equal(authored.status,200);const authorHtml=await authored.text();
  for(const section of ['summary','plans']){const navResponse=await fetch(base+'/partner/bank/'+id+'/'+section,{headers:bankHeaders});assert.equal(navResponse.status,200,section);const navHtml=await navResponse.text();assert(navHtml.includes('href="'+authoring+'"'),section+' contextual authoring action');assert(!navHtml.includes('data-bank-nav="plan-authoring"'),section+' duplicate sidebar action');assert(navHtml.includes('data-bank-nav="plans"'),section+' primary plans navigation');}
  for(const label of ['Owned Bank','مدیر آزمایشی','مدیر بانک','Draft plan','Published plan','بررسی پیش‌نویس','ایجاد طرح تأمین مالی','نرخ سود سالانه بانک','سقف کل منابع طرح','مدت تأمین مالی','اختصاصی سازمانی','رتبه‌های اعتباری مجاز'])assert(authorHtml.includes(label),label);
  const review=await fetch(base+authoring+'?draft='+reference,{headers:bankHeaders});
  assert.equal(review.status,200);const reviewHtml=await review.text();
  for(const label of ['خلاصه طرح','Draft plan','Exact terms','ویرایش طرح','انتشار طرح'])assert(reviewHtml.includes(label),label);
  assert(!reviewHtml.includes('<h2>ایجاد طرح تأمین مالی</h2>'));
  assert(!/<header[^>]*>[\s\S]*?مدیر آزمایشی[\s\S]*?<\/header>/.test(authorHtml.split('</header>')[0]+'</header>'));
  assert.equal((authorHtml.match(/data-bank-nav="settings"/g)??[]).length,1);assert.equal((authorHtml.match(/href="\/bank-auth\/sign_out\?rd=%2Fpartner%2Fbank"/g)??[]).length,1);
  assert(!authorHtml.includes(bankToken));assert(!authorHtml.includes('/brand/bank-mark.svg'));
  assert.equal((await fetch(base+authoring,{headers:{authorization:'Bearer '+bankToken}})).status,404);
  assert.equal((await fetch(base+'/partner/bank/'+foreign+'/plan-authoring',{headers:bankHeaders})).status,404);
  const postFields={action:'publish',id:reference,expectedTitle:'Draft plan',expectedTerms:'Exact terms',confirm:'true'};
  const rejected=await fetch(base+authoring+'/actions',{method:'POST',headers:{...bankHeaders,origin:'https://wrong.example.invalid'},body:new URLSearchParams(postFields),redirect:'manual'});assert.equal(rejected.status,403);
  const extra=await fetch(base+authoring+'/actions',{method:'POST',headers:{...bankHeaders,origin:'https://bank.example.invalid'},body:new URLSearchParams({...postFields,rate:'1'}),redirect:'manual'});assert.equal(extra.status,400);
  const unconfirmed=await fetch(base+authoring+'/actions',{method:'POST',headers:{...bankHeaders,origin:'https://bank.example.invalid'},body:new URLSearchParams({...postFields,confirm:'false'}),redirect:'manual'});assert.equal(unconfirmed.status,400);
  assert.equal(planWrites.length,0);
  const confirmed=await fetch(base+authoring+'/actions',{method:'POST',headers:{...bankHeaders,origin:'https://bank.example.invalid'},body:new URLSearchParams(postFields),redirect:'manual'});assert.equal(confirmed.status,303);assert(confirmed.headers.get('location').endsWith('?result=saved'));
  assert.deepEqual(planWrites,[{expectedTitle:'Draft plan',expectedTerms:'Exact terms',confirm:true}]);
  const settings='/partner/bank/'+id+'/settings', staff='/partner/bank/'+id+'/staff';
  const unavailable=await fetch(base+settings,{headers:bankHeaders});assert.equal(unavailable.status,200);const unavailableHtml=await unavailable.text();assert(unavailableHtml.includes('مدیریت کارکنان در حال حاضر در دسترس نیست.'));assert(!unavailableHtml.includes('href="'+staff+'"'));
  assert.equal((await fetch(base+staff,{headers:bankHeaders})).status,404);
  staffGranted=true;
  const available=await fetch(base+settings,{headers:bankHeaders});assert.equal(available.status,200);assert((await available.text()).includes('href="'+staff+'"'));
  const scopedStaff=await fetch(base+staff,{headers:bankHeaders});assert.equal(scopedStaff.status,200);assert((await scopedStaff.text()).includes('کارکنان'));
  assert.equal((await fetch(base+'/partner/bank/'+foreign+'/staff',{headers:bankHeaders})).status,404);
  const many=await fetch(base+'/partner/bank',{headers:{'x-forwarded-access-token':'bank.multi'},redirect:'manual'});assert.equal(many.status,404); // the central manager contract deliberately permits at most one bank
  const empty=await fetch(base+'/partner/bank',{headers:{'x-forwarded-access-token':'bank.none'},redirect:'manual'});assert.equal(empty.status,200);assert((await empty.text()).includes('در حال حاضر دسترسی فعال'));
  const spoofSelector=await fetch(base+'/partner/bank',{headers:{authorization:'Bearer bank.token'},redirect:'manual'});assert.equal(spoofSelector.status,404);
  const brokerHeaders={'x-forwarded-access-token':'broker.token'},orgHeaders={'x-forwarded-access-token':'org.token'};
  const singleBroker=await fetch(base+'/partner/brokerage',{headers:brokerHeaders,redirect:'manual'});assert.equal(singleBroker.status,307);assert.equal(singleBroker.headers.get('location'),'/partner/brokerage/'+id);
  const multiBroker=await fetch(base+'/partner/brokerage',{headers:{'x-forwarded-access-token':'broker.multi'},redirect:'manual'});assert.equal(multiBroker.status,200);assert((await multiBroker.text()).includes('Second Brokerage'));
  const singleOrg=await fetch(base+'/partner/organization',{headers:orgHeaders,redirect:'manual'});assert.equal(singleOrg.status,307);assert.equal(singleOrg.headers.get('location'),'/partner/organization/'+id+'/overview');
  const noneOrg=await fetch(base+'/partner/organization',{headers:{'x-forwarded-access-token':'org.none'},redirect:'manual'});assert.equal(noneOrg.status,200);assert((await noneOrg.text()).includes('در حال حاضر دسترسی فعالی'));
  for(const [role,h] of [['brokerage',brokerHeaders],['organization',orgHeaders]]){
   const path='/partner/'+role+'/'+id,settings=await fetch(base+path+'/settings',{headers:h});assert.equal(settings.status,200);assert(!(await settings.text()).includes('href="'+path+'/staff"'));
  }
  brokerStaffGranted=true;orgStaffGranted=true;
  for(const [role,h] of [['brokerage',brokerHeaders],['organization',orgHeaders]]){
   const path='/partner/'+role+'/'+id,settings=await fetch(base+path+'/settings',{headers:h});assert.equal(settings.status,200);assert((await settings.text()).includes('href="'+path+'/staff"'));
   assert.equal((await fetch(base+path+'/staff',{headers:h})).status,200);
   assert.equal((await fetch(base+'/partner/'+role+'/'+foreign+'/staff',{headers:h})).status,404);
  }
  const cases=[['bank',`/partner/bank/${id}/summary`,['Owned Bank','درخواست‌های نیازمند بررسی',reference,'دسترسی سریع','درخواست‌های مرتبط']],['broker',`/partner/brokerage/${id}`,['Owned Brokerage','فعالیت‌های اخیر','پرونده / دوره','سوابق عملیات مالی هنوز در دسترس نیست']],['broker',`/partner/brokerage/${id}/agreements`,['Exact recorded agreement','منابع و سود']],['org',`/partner/organization/${id}/overview`,['Owned Organization','مسیرهای پیگیری','آخرین وضعیت پرونده‌ها']],['org',`/partner/organization/${id}/bank-plans`,['Exact organization plan','طرح‌های بانکی']]];
  for(const [role,path,labels] of cases){const r=await fetch(base+path,{headers:{'x-forwarded-access-token':role==='bank'?bankToken:`${role}.token`,authorization:'Bearer forged'},redirect:'manual'}),html=await r.text();assert.equal(r.status,200,path);for(const label of labels)assert(html.includes(label),path+' '+label);assert.doesNotMatch(html,/بانک نمونه|کارگزاری نمونه|سازمان نمونه|محمد رضایی|۶۵۰٬۰۰۰٬۰۰۰/);assert(!html.includes(`${role}.token`));if(role==='bank'){assert(html.includes('مدیر آزمایشی'));assert(!html.split('</header>')[0].includes('مدیر آزمایشی'));assert(html.includes('مدیر بانک'));assert(!html.includes('/brand/bank-mark.svg'));assert(!html.includes(bankToken));assert(html.includes('href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank"'));for(const name of ['summary','requests','plans','receive-pay','settings'])assert(html.includes('data-bank-nav="'+name+'"'),name);for(const icon of ['requests','payments','plans'])assert(html.includes('data-bank-quick="'+icon+'"'),icon);}
   if(role==='broker'&&path===`/partner/brokerage/${id}`){assert(!html.includes('brokerage-operator__avatar--generic'));assert(!html.includes('/brand/dashboard-avatar.png'));}
   if(role==='org'&&path.endsWith('/overview')){assert(html.includes('سوابق پرونده‌های این سازمان هنوز در دسترس نیست.'));assert(html.includes('اطلاعات پرسنل هنوز در دسترس نیست.'));}
   const forged=await fetch(base+path,{headers:{authorization:`Bearer ${role}.token`},redirect:'manual'});assert.equal(forged.status,404,path+' spoof');}
  const bankPlanPath='/partner/bank/'+id+'/plans';
  const bankPlanHtml=await (await fetch(base+bankPlanPath,{headers:bankHeaders})).text();
  assert(bankPlanHtml.includes('خروجی اکسل'));assert(bankPlanHtml.includes('ایجاد و مدیریت طرح‌ها'));
  rosterGranted=true;shareGranted=true;
  const rosterPath='/partner/organization/'+id+'/personnel';
  const rosterHtml=await (await fetch(base+rosterPath,{headers:orgHeaders})).text();
  assert(rosterHtml.includes('بارگذاری فایل CSV'));assert(rosterHtml.includes('یا فهرست را اینجا جای‌گذاری کنید'));
  const sharePath='/partner/brokerage/'+id+'/agreements';
  const shareHtml=await (await fetch(base+sharePath,{headers:brokerHeaders})).text();
  assert(shareHtml.includes('سهم قابل پرداخت چارخونه'));assert(shareHtml.includes('ثبت درخواست پرداخت'));assert(!shareHtml.includes('name="amountToman"'));assert(shareHtml.includes('name="declarationId"'));
  const shareSubmit=base+'/partner/brokerage/'+id+'/platform-revenue',shareHeaders={...brokerHeaders,origin:'https://char-khoone.ir'};
  const payShare=(values,h=shareHeaders)=>fetch(shareSubmit,{method:'POST',headers:h,body:new URLSearchParams(values),redirect:'manual'});
  assert.equal((await payShare({declarationId:foreign,amountToman:'1'})).status,400);
  assert.equal((await payShare({declarationId:foreign},{...shareHeaders,origin:'https://bad.invalid'})).status,403);
  const paymentResult=await payShare({declarationId:foreign});
  assert.equal(paymentResult.status,303);assert(paymentResult.headers.get('location').includes('shareResult=saved'));assert.deepEqual(shareWrites,['']);

  for(const [role,path] of [['bank',`/partner/bank/${foreign}/summary`],['broker',`/partner/brokerage/${foreign}`],['org',`/partner/organization/${foreign}/overview`]])assert.equal((await fetch(base+path,{headers:{'x-forwarded-access-token':`${role}.token`},redirect:'manual'})).status,404,path);
 }finally{child.kill();await new Promise(r=>api.close(r));rmSync(dir,{recursive:true,force:true});}
});

test("built admin users page presents Persian digits and private credential policy while provisioning transport stays canonical", async () => {
 const id = "12345678-1234-4321-8123-123456789012";
 const provisioningId = "23456789-2345-4345-8234-234567890123";
 const partnerId = "34567890-3456-4345-8345-345678901234";
 const posted = [];
 const nominationId="45678901-4567-4456-8456-456789012345", grantCalls=[]; let summaryGranted=false,manualGrantState=null,staleRevoke=false,activeAccount=false;const operationalWrites=[],adminShareWrites=[];
 const grantPath=`/api/v1/admin/banks/${partnerId}/manager-nominations/${nominationId}/read-summary-grant`;
 const manualPath=grantPath.replace("read-summary-grant","manual-review-grant");
 const account = {
  id, username: "manager123", firstName:null, lastName:null, profileName:"مدیر آزمایشی 12",
  email:"manager123@example.invalid", enabled:false, emailVerified:false, createdTimestamp:Date.UTC(2026,11,25),
  provisioningCategory:"bank-manager", provisioningId, enabledAction:"enable",
 };
 const registration = {
  id:provisioningId,category:"bank-manager",partnerId,state:"created",subject:id,
  mobileRegistered:true,mobileVerified:true,passwordConfirmed:true,activationState:"not_started",
  activationAvailable:true,activationAuthorized:false,accountState:"disabled",
 };
 const api=httpServer(async(req,res)=>{
  const a=req.headers.authorization,p=new URL(req.url,"http://local").pathname;let body=null,status=404;
  if(a==="Bearer admin.fixture") {
   if(p==="/api/v1/internal-staff/directories/panel-access")body={mode:"admin"};
   if(p==="/api/v1/admin/users/directory")body={items:[activeAccount?{...account,firstName:"مدیر",lastName:"آزمایشی",enabled:true}:account,{...account,id:"22222222-2222-4222-8222-222222222222",username:"09120000001",profileName:"مشتری آزمایشی",provisioningCategory:null,provisioningId:null,isCustomer:true},{...account,id:"33333333-3333-4333-8333-333333333333",username:"09120000002",profileName:null,provisioningCategory:null,provisioningId:null,isCustomer:false},{...account,id:"44444444-4444-4444-8444-444444444444",username:"legacy-admin",profileName:null,provisioningCategory:null,provisioningId:null,isCustomer:false,isPlatformAdmin:true}],page:2,pageSize:25,hasMore:true};
   if(p==="/api/v1/admin/banks")body={items:[{id:partnerId,name:"بانک آزمایشی 2",partnerCode:1000001}],page:1,pageSize:25,hasMore:false};
   if(p===`/api/v1/admin/banks/${partnerId}`)body={id:partnerId,name:"بانک آزمایشی 2",partnerCode:1000001,bankId:"fixture-bank"};
   if(p===`/api/v1/admin/brokerages/${partnerId}/platform-revenue`&&req.method==="POST"){let raw="";for await(const chunk of req)raw+=chunk;adminShareWrites.push(JSON.parse(raw));body={id:JSON.parse(raw).id};}
   if(p===`/api/v1/admin/brokerages/${partnerId}/platform-revenue`&&req.method==="GET")body={brokerageId:partnerId,persianYear:1405,persianMonth:10,hasMore:false,agreements:[{id:provisioningId,contractReference:"قرارداد همکاری آزمایشی",ratePercent:"2.5"}],items:[{id:nominationId,agreementId:provisioningId,contractReference:"قرارداد همکاری آزمایشی",persianYear:1405,persianMonth:8,amountRial:"60000000",declaredByAdmin:true,paymentRequested:false,confirmedAtUtc:null}]};
   if(p===`/api/v1/admin/banks/${partnerId}/manager-nominations/current`)body={id:nominationId,partnerId,userId:id,nominatedAtUtc:"2026-12-25T00:00:00Z",cancelledAtUtc:null};
   if(p===`/api/v1/admin/banks/${partnerId}/staff-nominations`)body={items:[],page:1,pageSize:25,hasMore:false};
   if(p===grantPath&&req.method==="GET"&&summaryGranted)body={nominationId,userId:id,bankId:"fixture-bank",capability:"summary",authorizedAtUtc:"2026-12-25T00:00:00Z",revokedAtUtc:null};
   if(p===grantPath&&req.method==="PUT"){let raw="";for await(const chunk of req)raw+=chunk;grantCalls.push({path:p,body:raw});summaryGranted=true;res.writeHead(204);res.end();return;}
   if(p===manualPath&&req.method==="GET"&&manualGrantState)body={nominationId,userId:id,bankId:"fixture-bank",authorizedAtUtc:"2026-12-25T00:00:00Z",revokedAtUtc:manualGrantState==="revoked"?"2026-12-26T00:00:00Z":null};
   if((p===manualPath&&req.method==="PUT")||(p===manualPath+"/revoke"&&req.method==="POST")){
    let raw="";for await(const chunk of req)raw+=chunk;operationalWrites.push({path:p,body:raw});
    if(req.method==="PUT")manualGrantState="active";else if(!staleRevoke)manualGrantState="revoked";
    res.writeHead(204);res.end();return;
   }
   if(p==="/api/v1/admin/users/provisioning")body={items:[{id:provisioningId,category:"bank-manager",state:"created",subject:id,activationState:"not_started",partnerName:"بانک آزمایشی 2",requestedAtUtc:"2026-12-25T00:00:00Z"}],page:1,hasMore:false};
   if(p===`/api/v1/admin/users/provisioning/${provisioningId}` && req.method==="GET")body=activeAccount?{...registration,activationState:"activated",accountState:"enabled",internalUserId:id}:registration;
   if(p===`/api/v1/admin/users/provisioning/${provisioningId}` && req.method==="PUT"){
    let raw="";for await(const chunk of req)raw+=chunk;posted.push(JSON.parse(raw));body=registration;
   }
  }
  if(a==="Bearer staff.fixture") {
   if(p==="/api/v1/internal-staff/directories/panel-access")body={mode:"staff",permissions:{canReadBanks:false,canReadOrganizations:false,canReadBrokerages:false},operations:{canReadCaseQueue:false,canReadPaymentQueue:false,canReadUserDirectory:true,canCreateUser:false,canReadCaseDetail:false}};
   if(p==="/api/v1/internal-staff/operations/users")body={items:[account],page:1,pageSize:25,hasMore:false};
  }
  if(body!==null)status=200;
  res.writeHead(status,{"content-type":"application/json"});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,"127.0.0.1");await once(api,"listening");
 const probe=httpServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");const port=probe.address().port;await new Promise(r=>probe.close(r));
 const base="http://127.0.0.1:"+port, origin="https://admin.example.invalid";
 const env={...process.env,NODE_ENV:"production",HOSTNAME:"127.0.0.1",PORT:String(port),CHARKHOONE_API_BASE_URL:"http://127.0.0.1:"+api.address().port,
  CHARKHOONE_ADMIN_PREVIEW_MODE:"false",CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED:"true",CHARKHOONE_ADMIN_ACCOUNT_PROVISIONING_ENABLED:"true",CHARKHOONE_BROKERAGE_PLATFORM_REVENUE_WEB_ENABLED:"true",CHARKHOONE_ADMIN_PARTNER_PEOPLE_ENABLED:"true",CHARKHOONE_ADMIN_BANK_READ_GRANTS_ENABLED:"true",CHARKHOONE_ADMIN_BANK_PLAN_GRANTS_ENABLED:"true",CHARKHOONE_ADMIN_BANK_MANUAL_REVIEW_GRANTS_ENABLED:"true",CHARKHOONE_ADMIN_BANK_FUNDING_EVIDENCE_GRANTS_ENABLED:"false",
  CHARKHOONE_ADMIN_PARTNER_ORIGIN:origin,NEXT_TELEMETRY_DISABLED:"1"};
 const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),env,stdio:["ignore","pipe","pipe"]});let logs="";
 child.stdout.on("data",d=>logs+=d);child.stderr.on("data",d=>logs+=d);
 const headers={authorization:"Bearer admin.fixture"};
 try{
  let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+"/admin/login",{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break}}catch{}await sleep(500)}assert(ready,logs.slice(-2000));
  const response=await fetch(base+"/admin/users?page=2",{headers,redirect:"manual"});
  assert.equal(response.status,200);const html=await response.text();
  assert(html.includes("manager۱۲۳"));
  assert.doesNotMatch(html,/<small dir="ltr">۱۲۳۴۵۶۷۸-۱۲۳۴-۴۳۲۱-۸۱۲۳-۱۲۳۴۵۶۷۸۹۰۱۲<\/small>/);
  assert(html.includes("مدیر آزمایشی ۱۲"));assert(!html.includes("نام ثبت‌شده در پروفایل"));
  assert(html.includes("manager۱۲۳@example.invalid"));
  assert.match(html,/<td>مشتری<\/td>/);assert.match(html,/<td>نقش تأیید نشده<\/td>/);assert.match(html,/<td>مدیر چارخونه<\/td>/);
  assert(html.includes('href="/admin/users?category=internal-staff"'));
  assert(html.includes('href="/admin/users?view=requests"'));
  assert(html.includes(`href="/admin/users?provisioningId=${provisioningId}"`));
  assert(html.includes(`action="/admin/api/users/${id}/enabled"`));
  assert(html.includes("صفحهٔ <!-- -->۲"));assert(html.includes('href="/admin/users?page=3"'));
  assert(!html.includes('action="/admin/api/users/provisioning"'));
  assert(!html.includes('id="account-requests"'));
  assert(!html.includes("admin.fixture"));
  const create=await fetch(base+"/admin/users?category=bank-manager",{headers});
  assert.equal(create.status,200);const createHtml=await create.text();
  assert(createHtml.includes("بانک آزمایشی ۲"));assert(createHtml.includes("۱۰۰۰۰۰۱"));
  assert(createHtml.includes("صاحب حساب، موبایل خود را تأیید و رمز شخصی‌اش را انتخاب می‌کند."));
  assert(createHtml.includes(`value="${partnerId}"`));
  assert(createHtml.includes('placeholder="۰۹…"'));assert.match(createHtml,/<input type="hidden" name="mobile" value=""/);
  assert.doesNotMatch(createHtml,/<input[^>]+(?:name="(?:password|otp)"|type="password")/);
  assert(!createHtml.includes('action="/admin/api/users/'+id+'/enabled"'));
  assert(!createHtml.includes('id="account-requests"'));
  const history=await fetch(base+"/admin/users?view=requests",{headers});
  assert.equal(history.status,200);const historyHtml=await history.text();
  assert(historyHtml.includes('id="account-requests"'));
  assert(historyHtml.includes("بانک آزمایشی ۲"));
  assert(historyHtml.includes(`href="/admin/users?provisioningId=${provisioningId}"`));
  assert(!historyHtml.includes('action="/admin/api/users/provisioning"'));
  assert(!historyHtml.includes('action="/admin/api/users/'+id+'/enabled"'));
  const follow=await fetch(base+"/admin/users?provisioningId="+provisioningId,{headers});
  assert.equal(follow.status,200);const followHtml=await follow.text();
  assert(!followHtml.includes("۲۳۴۵۶۷۸۹-۲۳۴۵-۴۳۴۵-۸۲۳۴-۲۳۴۵۶۷۸۹۰۱۲۳"));
  assert(!followHtml.includes("شناسه حساب:"));assert(!followHtml.includes("شناسه درخواست:"));
  assert(followHtml.includes("ثبت رمز شخصی توسط صاحب حساب تأیید شده است"));
  assert(followHtml.includes(`name="id" value="${provisioningId}"`));
  assert(followHtml.includes('name="action" value="activate"'));
  assert.doesNotMatch(followHtml,/<input[^>]+(?:name="(?:password|otp)"|type="password")/);
  const peoplePath="/admin/partners/people?kind=banks&partner="+partnerId;
  const people=await fetch(base+peoplePath,{headers});assert.equal(people.status,200);
  const peopleHtml=await people.text();assert(peopleHtml.includes('value="bank-summary-grant"'));assert(peopleHtml.includes("فعال‌کردن دسترسی مشاهده"));
  assert(peopleHtml.includes('href="/admin/partners/bank-plan-authoring?partner='+partnerId+'"'));
  activeAccount=true;summaryGranted=true;
  const scopedHtml=await (await fetch(base+peoplePath+"&provisioningId="+provisioningId,{headers})).text();
  assert(scopedHtml.includes("مدیر آزمایشی"));assert(!scopedHtml.includes("legacy-admin"));assert(!scopedHtml.includes("09120000001"));
  const activeFollow=await (await fetch(base+"/admin/users?provisioningId="+provisioningId,{headers})).text();
  assert(activeFollow.includes('max="5" value="5"'));assert(activeFollow.includes("مدیریت دسترسی‌ها"));
  const shareAdmin=await (await fetch(base+"/admin/partners/brokerage-resources?partner="+partnerId,{headers})).text();
  assert(shareAdmin.includes("تعیین مبلغ سهم چارخونه"));assert(shareAdmin.includes('name="amountToman"'));assert(!shareAdmin.includes('name="declarationId"'));
  const shareForm={partner:partnerId,id:nominationId,agreementId:provisioningId,year:'۱۴۰۵',month:'۸',amountToman:'۶٬۰۰۰٬۰۰۰',confirm:'yes'};
  const declareShare=(v,h=headers)=>fetch(base+'/admin/api/partners/platform-revenue',{method:'POST',headers:{...h,origin},body:new URLSearchParams(v),redirect:'manual'});
  assert.equal((await declareShare(shareForm,{authorization:'Bearer staff.fixture'})).status,403);
  const declared=await declareShare(shareForm);assert.equal(declared.status,303);assert(declared.headers.get('location').includes('shareResult=saved'));
  assert.deepEqual(adminShareWrites,[{id:nominationId,agreementId:provisioningId,persianYear:1405,persianMonth:8,amountRial:'60000000',confirm:true}]);

  activeAccount=false;summaryGranted=false;
  const foreignPeople=await fetch(base+"/admin/partners/people?kind=banks&partner="+id,{headers});
  assert(!(await foreignPeople.text()).includes('href="/admin/partners/bank-plan-authoring?partner='));
  const ops={partner:partnerId,nominationId,capability:"manual-review",operation:"grant",confirm:"true"};
  const opRoute=base+"/admin/api/partners/bank-operational-grant";
  const sendOp=(values,options={})=>fetch(opRoute,{method:"POST",headers:{...headers,origin,...options.headers},body:values instanceof URLSearchParams?values:new URLSearchParams(values),redirect:"manual"});
  assert.equal((await sendOp(ops,{headers:{origin:"https://bad.invalid"}})).status,403);
  assert.equal((await sendOp({...ops,extra:"x"})).status,400);
  const duplicate=new URLSearchParams(ops);duplicate.append("capability","manual-review");
  assert.equal((await sendOp(duplicate)).status,400);
  assert.equal((await sendOp(ops,{headers:{authorization:"Bearer staff.fixture"}})).status,403);
  assert.equal((await sendOp({...ops,capability:"funding-evidence"})).status,404);
  const foreignOp=await sendOp({...ops,nominationId:id});assert.equal(foreignOp.status,303);assert(foreignOp.headers.get("location").includes("result=error"));assert.equal(operationalWrites.length,0);
  const grantOp=await sendOp(ops);assert.equal(grantOp.status,303);assert(grantOp.headers.get("location").includes("result=saved"));
  assert.deepEqual(operationalWrites,[{path:manualPath,body:""}]);
  staleRevoke=true;const stale=await sendOp({...ops,operation:"revoke"});assert.equal(stale.status,303);assert(stale.headers.get("location").includes("result=error"));
  staleRevoke=false;const revoked=await sendOp({...ops,operation:"revoke"});assert.equal(revoked.status,303);assert(revoked.headers.get("location").includes("result=saved"));
  assert(operationalWrites.every(call=>call.path===manualPath||call.path===manualPath+"/revoke"));
  const grantForm={kind:"banks",partner:partnerId,nominationId,action:"bank-summary-grant",confirm:"true"};
  const noConfirm=await fetch(base+"/admin/api/partners/people",{method:"POST",headers:{...headers,origin},body:new URLSearchParams({...grantForm,confirm:"false"}),redirect:"manual"});assert.equal(noConfirm.status,403);assert.equal(grantCalls.length,0);
  const grantResult=await fetch(base+"/admin/api/partners/people",{method:"POST",headers:{...headers,origin},body:new URLSearchParams(grantForm),redirect:"manual"});assert.equal(grantResult.status,303);assert(grantResult.headers.get("location").includes("result=saved"));
  assert.deepEqual(grantCalls,[{path:grantPath,body:""}]);
  const grantReadback=await fetch(base+peoplePath,{headers});assert.equal(grantReadback.status,200);assert((await grantReadback.text()).includes('value="bank-summary-revoke"'));
  const staff=await fetch(base+"/admin/users",{headers:{authorization:"Bearer staff.fixture"}});
  assert.equal(staff.status,200);const staffHtml=await staff.text();
  assert(!staffHtml.includes("مدیر آزمایشی ۱۲"));
  assert(!staffHtml.includes('action="/admin/api/users/provisioning"'));
  assert(!staffHtml.includes("ایجاد حساب"));
  for(const path of ["/admin/users?category=bank-manager","/admin/users?view=requests","/admin/users?provisioningId="+provisioningId]){
    const denied=await fetch(base+path,{headers:{authorization:"Bearer staff.fixture"}});
    assert.equal(denied.status,200);const deniedHtml=await denied.text();
    assert(!deniedHtml.includes('action="/admin/api/users/provisioning"'));assert(!deniedHtml.includes('id="account-requests"'));assert(!deniedHtml.includes('value="'+partnerId+'"'));
  }
  const form={id:provisioningId,category:"bank-manager",partnerId,username:"manager123",mobile:"۰۹۱۲۳۴۵۶۷۸۹",email:"",firstName:"",lastName:""};
  const submitted=await fetch(base+"/admin/api/users/provisioning",{method:"POST",headers:{...headers,origin},body:new URLSearchParams(form),redirect:"manual"});
  assert.equal(submitted.status,303);
  assert.equal(submitted.headers.get("location"),origin+"/admin/users?provisioningId="+provisioningId);
  assert.deepEqual(posted,[{category:"bank-manager",partnerId,username:"manager123",mobile:"09123456789",email:null,firstName:null,lastName:null}]);
  for(const forbidden of ["password","otp"]){
   const denied=await fetch(base+"/admin/api/users/provisioning",{method:"POST",headers:{...headers,origin},body:new URLSearchParams({...form,[forbidden]:"unwanted"}),redirect:"manual"});
   assert.equal(denied.status,400);
  }
  assert.equal(posted.length,1);
 }finally{child.kill();await new Promise(r=>api.close(r));}
});

// Exercise the aggregate profit page and its scoped, same-origin form mutation in the built Next app.
import "./brokerage-profit-ssr.test.mjs";

// Shared confirmed payment read and export entry points across bank, organization and admin.
import "./confirmed-payments-ssr.test.mjs";

// Exact tenant and organization structured collection request entry points.
import "./structured-collection-ssr.test.mjs";
import "./structured-payout-ssr.test.mjs";
import "./bound-contribution-ssr.test.mjs";
