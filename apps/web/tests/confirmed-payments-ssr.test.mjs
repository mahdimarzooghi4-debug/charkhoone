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

test("built bank, organization and admin show the same confirmed payment, separate from manual receipts; exact scopes and no partial Excel",async()=>{
 const tmp=mkdtempSync(join(tmpdir(),"ck-confirmed-payments-ssr-")),key=join(tmp,"key.pem"),cert=join(tmp,"cert.pem");
 // Generate cert with local SAN; the generated production app verifies the fixture TLS.
 execFileSync("openssl",["req","-x509","-newkey","rsa:2048","-sha256","-nodes","-days","1","-subj","/CN=127.0.0.1","-addext","subjectAltName=IP:127.0.0.1","-keyout",key,"-out",cert],{stdio:"ignore"});
 const bank="11111111-1111-4111-8111-111111111111",org="22222222-2222-4222-8222-222222222222",contract="33333333-3333-4333-8333-333333333333",consent="44444444-4444-4444-8444-444444444444",payment="55555555-5555-4555-8555-1234abcdef56",caseRef="66666666-6666-4666-8666-666666666666";
 const bankRoot="/api/v1/partners/banks/"+bank,orgRoot="/api/v1/partners/organizations/"+org,adminRoot="/api/v1/admin";
 const row={id:payment,caseReference:caseRef,contractId:contract,purpose:"OrganizationShare",sourceKind:"Organization",destinationKind:"CharKhooneSettlement",amountRial:"100",currency:"IRR",confirmedAtUtc:"2026-12-01T10:00:00Z"};
 const orgRow={...row,caseReference:consent,contractId:null};
 let tooLarge=false;const reads=[];
 const api=httpsServer({key:readFileSync(key),cert:readFileSync(cert)},async(req,res)=>{
   const a=req.headers.authorization,p=req.url;let body=null;
   const scope=a==="Bearer bank.token"?"bank":a==="Bearer org.token"?"organization":a==="Bearer admin.token"?"admin":null;
   const root=scope==="bank"?bankRoot:scope==="organization"?orgRoot:scope==="admin"?adminRoot:"";
   const scopeId=scope==="bank"?bank:scope==="organization"?org:null,ownRow=scope==="organization"?orgRow:row;
   if(root&&p===root+"/confirmed-payments/export"){
     reads.push([scope,p]);
     if(tooLarge){res.writeHead(409);res.end();return;}
     body={scopeId,report:scope+"-confirmed-payments",rows:[[ownRow.caseReference||"",ownRow.contractId||"",ownRow.purpose,ownRow.sourceKind,ownRow.destinationKind,ownRow.amountRial,ownRow.confirmedAtUtc]]};
   }
   if(root&&p===root+"/confirmed-payments?page=1"){reads.push([scope,p]);body={scopeId,page:1,pageSize:25,hasMore:false,items:[ownRow]};}
   if(scope==="bank"&&p===bankRoot+"/read-summary?page=1&pageSize=20")body={partnerId:bank,bankId:"bank-fixture",bankName:"بانک آزمایشی",page:1,pageSize:20,hasMore:false,items:[]};
   if(scope==="organization"&&p===orgRoot+"/overview?page=1")body={organization:{id:org,name:"سازمان آزمایشی",partnerCode:3000001},plans:{page:1,pageSize:25,hasMore:false,items:[]},casesAvailable:false};
   if(scope==="admin"&&p==="/api/v1/internal-staff/directories/panel-access")body={mode:"admin"};
   if(a==="Bearer employee.token"&&p==="/api/v1/internal-staff/directories/panel-access")body={mode:"staff",permissions:{canReadBanks:false,canReadOrganizations:false,canReadBrokerages:false},operations:{canReadCaseQueue:false,canReadPaymentQueue:true,canReadUserDirectory:false,canCreateUser:false,canReadCaseDetail:false}};
   // Legacy admin queue deliberately unavailable; confirmed history remains separately visible.
   res.writeHead(body===null?404:200,{"content-type":"application/json"});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,"127.0.0.1");await once(api,"listening");
 const probe=httpServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");const port=probe.address().port;await new Promise(r=>probe.close(r));
 const base="http://127.0.0.1:"+port;
 const env={...process.env,NODE_ENV:"production",HOSTNAME:"127.0.0.1",PORT:String(port),NODE_EXTRA_CA_CERTS:cert,
   CHARKHOONE_API_BASE_URL:"https://127.0.0.1:"+api.address().port,CHARKHOONE_BANK_WEB_INGRESS_ENABLED:"true",CHARKHOONE_BANK_READ_WEB_ENABLED:"true",
   CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED:"true",CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED:"true",
   CHARKHOONE_ADMIN_PREVIEW_MODE:"false",CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED:"true",NEXT_TELEMETRY_DISABLED:"1"};
 const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),env,stdio:["ignore","pipe","pipe"]});let logs="";
 child.stdout.on("data",d=>logs+=d);child.stderr.on("data",d=>logs+=d);
 let ready=false;
 try{
  for(let i=0;i<60;i++){try{const r=await fetch(base+"/login",{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break;}}catch{}await sleep(500);}
  assert(ready,logs.slice(-2000));
  const bankHeaders={"x-forwarded-access-token":"bank.token"},orgHeaders={"x-forwarded-access-token":"org.token"},adminHeaders={authorization:"Bearer admin.token"};
  const bankPage="/partner/bank/"+bank+"/receive-pay",orgPage="/partner/organization/"+org+"/payments",adminPage="/admin/payments";
  for(const [path,h] of [[bankPage,bankHeaders],[orgPage,orgHeaders],[adminPage,adminHeaders]]){
    const r=await fetch(base+path,{headers:h});assert.equal(r.status,200,path);const html=await r.text();
    for(const text of ["پرداخت‌های تأییدشده","سهم سازمان","۱۰ تومان","…"+payment.slice(-8).toUpperCase(),"تأییدشده"])assert(html.includes(text),path+" "+text);
    assert(!html.replace(/<script\b[^>]*>[\s\S]*?<\/script>/gi,"").includes(payment));assert(!html.includes("bank.token")&&!html.includes("org.token")&&!html.includes("admin.token"));
    if(path===orgPage){assert(html.includes("مرجع رضایت پرونده"));assert(!html.includes("…"+contract.slice(-8).toUpperCase()));}
  }
  assert.equal((await fetch(base+"/partner/bank/"+org+"/receive-pay",{headers:bankHeaders})).status,404);
  assert.equal((await fetch(base+orgPage,{headers:{authorization:"Bearer org.token"}})).status,404);
  const before=reads.length;
  const staffPage=await fetch(base+adminPage,{headers:{authorization:"Bearer employee.token"}});assert(!(await staffPage.text()).includes("…"+payment.slice(-8).toUpperCase()));assert.equal(reads.length,before);
  for(const [path,h] of [["/partner/bank/"+bank+"/reports/bank-confirmed-payments",bankHeaders],["/partner/organization/"+org+"/reports/organization-confirmed-payments",orgHeaders],["/admin/payments/confirmed-export",adminHeaders]]){
    const ex=await fetch(base+path,{headers:h});assert.equal(ex.status,200,path);assert.match(ex.headers.get("content-type"),/spreadsheetml/);assert.equal(ex.headers.get("cache-control"),"private, no-store");
    assert.equal(new DataView(await ex.arrayBuffer()).getUint32(0,true),0x04034b50);
    tooLarge=true;assert.equal((await fetch(base+path,{headers:h})).status,409);tooLarge=false;
    assert.equal((await fetch(base+path+"?scopeId="+org,{headers:h})).status,400);
  }
  assert.equal((await fetch(base+"/partner/bank/"+bank+"/reports/bank-confirmed-payments",{headers:orgHeaders})).status,404);
  const denied=await fetch(base+"/admin/payments/confirmed-export",{headers:{authorization:"Bearer employee.token"}});assert([403,404].includes(denied.status));
 }finally{child.kill();await new Promise(r=>api.close(r));rmSync(tmp,{recursive:true,force:true});}
});
