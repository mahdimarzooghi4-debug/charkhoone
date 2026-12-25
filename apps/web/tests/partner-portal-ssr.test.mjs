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
 const id='11111111-1111-4111-8111-111111111111',foreign='22222222-2222-4222-8222-222222222222',reference='33333333-3333-4333-8333-333333333333';
 const api=httpsServer({key:readFileSync(key),cert:readFileSync(cert)},(req,res)=>{
  const a=req.headers.authorization,p=req.url;let body=null;
  if(a==='Bearer bank.token'){
   if(p==='/api/v1/partners/banks/accessible')body=[{partnerId:id,bankId:'test-bank',bankName:'Owned Bank'}];
   if(p===`/api/v1/partners/banks/${id}/read-summary?page=1&pageSize=20`)body={partnerId:id,bankId:'test-bank',bankName:'Owned Bank',page:1,pageSize:20,hasMore:false,items:[{planId:foreign,version:'v1',title:'Bank plan',scope:'Public',status:'Published',interestTerms:'Terms',termMonths:12,applications:[]}]};
   if(p===`/api/v1/partners/banks/${id}/request-references?page=1&pageSize=20`)body={partnerId:id,bankId:'test-bank',bankName:'Owned Bank',page:1,pageSize:20,hasMore:false,items:[{applicationId:reference,planId:foreign,version:'v1',planTitle:'Bank plan',status:'BankApprovalPending',createdAtUtc:'2026-12-25T00:00:00Z'}]};
  }else if(a==='Bearer broker.token'){
   if(p==='/api/v1/brokerages/own?page=1')body={page:1,hasMore:false,items:[{brokerageId:id,name:'Owned Brokerage'}]};
   if(p===`/api/v1/brokerages/${id}/overview`)body={brokerageId:id,name:'Owned Brokerage',staffCount:1,activeStaffCount:1,activeManagerCount:1,agreementReadAvailable:true};
   if(p===`/api/v1/brokerages/${id}/agreements?page=1`)body={brokerageId:id,name:'Owned Brokerage',page:1,hasMore:false,items:[{agreementId:reference,contractReference:'Exact recorded agreement',ratePercent:'2.5000',startsOn:'2026-12-25',endsOn:null}]};
  }else if(a==='Bearer org.token'){
   if(p==='/api/v1/partners/organizations/accessible')body=[{id,name:'Owned Organization',partnerCode:3000001}];
   if(p===`/api/v1/partners/organizations/${id}/overview?page=1`)body={organization:{id,name:'Owned Organization',partnerCode:3000001},plans:{items:[{id:reference,bankName:'Owned Bank',title:'Exact organization plan',version:'v1',termMonths:12,interestTerms:'Terms'}],page:1,pageSize:25,hasMore:false},casesAvailable:false};
  }
  res.writeHead(body===null?404:200,{'content-type':'application/json'});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,'127.0.0.1');await once(api,'listening');
 const probe=httpServer();probe.listen(0,'127.0.0.1');await once(probe,'listening');const port=probe.address().port;await new Promise(r=>probe.close(r));const base='http://127.0.0.1:'+port;
 const env={...process.env,NODE_ENV:'production',HOSTNAME:'127.0.0.1',PORT:String(port),NODE_EXTRA_CA_CERTS:cert,CHARKHOONE_API_BASE_URL:'https://127.0.0.1:'+api.address().port,CHARKHOONE_BANK_WEB_INGRESS_ENABLED:'true',CHARKHOONE_BANK_READ_WEB_ENABLED:'true',CHARKHOONE_BANK_REQUEST_REFERENCES_WEB_ENABLED:'true',CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED:'true',CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED:'true',CHARKHOONE_BROKERAGE_AGREEMENTS_WEB_ENABLED:'true',CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED:'true',CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED:'true',NEXT_TELEMETRY_DISABLED:'1'};
 const child=spawn(process.execPath,['.next/standalone/server.js'],{cwd:process.cwd(),env,stdio:['ignore','pipe','pipe']});let logs='';child.stdout.on('data',d=>logs+=d);child.stderr.on('data',d=>logs+=d);
 try{
  let ready=false;for(let i=0;i<60;i++){try{const r=await fetch(base+'/login',{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break}}catch{}await sleep(500)}assert(ready,logs.slice(-2000));
  const cases=[['bank',`/partner/bank/${id}/summary`,['Owned Bank','درخواست‌های نیازمند بررسی',reference,'دسترسی سریع']],['broker',`/partner/brokerage/${id}`,['Owned Brokerage','عملیات قابل پیگیری','پرونده / دوره','سوابق عملیات مالی هنوز در دسترس نیست']],['broker',`/partner/brokerage/${id}/agreements`,['Exact recorded agreement','منابع و سود']],['org',`/partner/organization/${id}/overview`,['Owned Organization','مسیرهای پیگیری','آخرین وضعیت پرونده‌ها']],['org',`/partner/organization/${id}/bank-plans`,['Exact organization plan','طرح‌های بانکی']],['org','/partner/organization',['Owned Organization','ورود به پنل']]];
  for(const [role,path,labels] of cases){const r=await fetch(base+path,{headers:{'x-forwarded-access-token':`${role}.token`,authorization:'Bearer forged'},redirect:'manual'}),html=await r.text();assert.equal(r.status,200,path);for(const label of labels)assert(html.includes(label),path+' '+label);assert.doesNotMatch(html,/بانک نمونه|کارگزاری نمونه|سازمان نمونه|محمد رضایی|۶۵۰٬۰۰۰٬۰۰۰/);assert(!html.includes(`${role}.token`));if(role==='bank'){for(const name of ['summary','requests','plans','receive-pay','settings'])assert(html.includes('data-bank-nav="'+name+'"'),name);for(const icon of ['requests','payments','plans'])assert(html.includes('data-bank-quick="'+icon+'"'),icon);}
   if(role==='broker'&&path===`/partner/brokerage/${id}`){assert(html.includes('brokerage-operator__avatar--generic'));assert(!html.includes('/brand/dashboard-avatar.png'));}
   if(role==='org'&&path.endsWith('/overview')){assert(html.includes('سوابق پرونده‌های این سازمان هنوز در دسترس نیست.'));assert(html.includes('اطلاعات پرسنل هنوز در دسترس نیست.'));}
   const forged=await fetch(base+path,{headers:{authorization:`Bearer ${role}.token`},redirect:'manual'});assert.equal(forged.status,404,path+' spoof');}
  for(const [role,path] of [['bank',`/partner/bank/${foreign}/summary`],['broker',`/partner/brokerage/${foreign}`],['org',`/partner/organization/${foreign}/overview`]])assert.equal((await fetch(base+path,{headers:{'x-forwarded-access-token':`${role}.token`},redirect:'manual'})).status,404,path);
 }finally{child.kill();await new Promise(r=>api.close(r));rmSync(dir,{recursive:true,force:true});}
});
