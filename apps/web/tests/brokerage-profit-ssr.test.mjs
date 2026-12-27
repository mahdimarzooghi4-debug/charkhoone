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

test("built brokerage dashboard and same-origin mutation use exact scoped report and payment request; never show queued payment as paid",async()=>{
 const tmp=mkdtempSync(join(tmpdir(),"ck-brokerage-profit-ssr-"));
 const key=join(tmp,"key.pem"),cert=join(tmp,"cert.pem");
 execFileSync("openssl",["req","-x509","-newkey","rsa:2048","-sha256","-nodes","-days","1","-subj","/CN=127.0.0.1","-addext","subjectAltName=IP:127.0.0.1","-keyout",key,"-out",cert],{stdio:"ignore"});
 const id="11111111-1111-4111-8111-111111111111",foreign="22222222-2222-4222-8222-222222222222",reference="33333333-3333-4333-8333-333333333333";
 const baseApi="/api/v1/brokerages/"+id;
 const requests=[],reads=[];let paid=false,requested=false,reported=false,exportTooLarge=false,employeeReportRevoked=false;
 const manager={brokerageId:id,name:"Owned Brokerage",staffCount:1,activeStaffCount:1,activeManagerCount:1,agreementReadAvailable:false};
 const api=httpsServer({key:readFileSync(key),cert:readFileSync(cert)},async(req,res)=>{
   const a=req.headers.authorization,p=req.url;let body=null;
   const exportRoot=a==="Bearer broker.token"?baseApi:a==="Bearer admin.token"?"/api/v1/admin/brokerages/"+id:"";
   if(exportRoot&&(p===exportRoot+"/resources/export"||p===exportRoot+"/monthly-profits/export")){
      reads.push(p);
      if(exportTooLarge){res.writeHead(409);res.end();return;}
      const resource=p.endsWith("/resources/export"),report=resource?"brokerage-resources":"brokerage-monthly-profits";
      const result={scopeId:id,report,rows:resource?[[id,foreign,"BankFunding","Bank","Brokerage","100","2026-12-01T10:00:00Z"]]:[["1405","8","28","2.8","130","0","130","2026-12-01T10:00:00Z","requested","0"]]};
      res.writeHead(200,{"content-type":"application/json"});res.end(JSON.stringify(result));return;
   }
   if(a==="Bearer broker.token"){
     if(p===baseApi+"/overview")body=manager;
     if(p===baseApi+"/resources?page=1"){reads.push(p);body={brokerageId:id,name:manager.name,page:1,hasMore:false,bankInRial:"100",settlementInRial:"30",recordedReturnRial:"0",netRecordedRial:"130",hasConfirmedResources:true,items:[{instructionId:reference,contractId:foreign,caseId:id,purpose:"BankFunding",sourceKind:"Bank",destinationKind:"Brokerage",amountRial:"100",confirmedAtUtc:"2026-12-01T10:00:00Z"}]};}
     if(p===baseApi+"/monthly-profits?page=1"){reads.push(p);body={brokerageId:id,name:manager.name,page:1,hasMore:false,items:reported?[{id:reference,persianYear:1405,persianMonth:8,profitRial:"28",reportedRatePercent:"2.8",reportedAtUtc:"2026-12-01T10:00:00Z",principalInRial:"130",principalReturnRial:"0",netRecordedRial:"130",paymentRequested:requested,paidRial:paid?"28":"0"}]:[]};}
     if(req.method==="POST"&&(p===baseApi+"/monthly-profits"||p===baseApi+"/monthly-profits/"+reference+"/payment-request")){
       let raw="";for await(const chunk of req)raw+=chunk;
       requests.push({path:p,body:raw?JSON.parse(raw):null});
       if(p.endsWith("/payment-request"))requested=true;else reported=true;
       body={id:reference};
     }
   }else if(a==="Bearer admin.token"){
     const adminRoot="/api/v1/admin/brokerages/"+id;
     if(p==="/api/v1/internal-staff/directories/panel-access")body={mode:"admin"};
     if(p===adminRoot+"/resources?page=1"){reads.push(p);body={brokerageId:id,name:manager.name,page:1,hasMore:false,bankInRial:"100",settlementInRial:"30",recordedReturnRial:"0",netRecordedRial:"130",hasConfirmedResources:true,items:[{instructionId:reference,contractId:foreign,caseId:id,purpose:"BankFunding",sourceKind:"Bank",destinationKind:"Brokerage",amountRial:"100",confirmedAtUtc:"2026-12-01T10:00:00Z"}]};}
     if(p===adminRoot+"/monthly-profits?page=1"){reads.push(p);body={brokerageId:id,name:manager.name,page:1,hasMore:false,items:[{id:reference,persianYear:1405,persianMonth:8,profitRial:"28",reportedRatePercent:"2.8",reportedAtUtc:"2026-12-01T10:00:00Z",principalInRial:"130",principalReturnRial:"0",netRecordedRial:"130",paymentRequested:requested,paidRial:paid?"28":"0"}]};}
   }else if(["Bearer employee.token","Bearer resource.token","Bearer reporter.token","Bearer requester.token","Bearer none.token"].includes(a)){
     const agreement=a==="Bearer employee.token",resourcesRead=a==="Bearer resource.token",profitsReport=a==="Bearer reporter.token"&&!employeeReportRevoked,profitsRequest=a==="Bearer requester.token";
     if(p===baseApi+"/employee-overview")body={brokerageId:id,name:manager.name,role:"operations",agreementReadAvailable:agreement};
     if(p===baseApi+"/employee-profit-capabilities")body={brokerageId:id,resourcesRead,profitsReport,profitsRequest};
     if(agreement&&p===baseApi+"/employee-agreements?page=1")body={brokerageId:id,name:manager.name,page:1,hasMore:false,items:[]};
     if(resourcesRead&&p===baseApi+"/resources?page=1"){reads.push(a+":"+p);body={brokerageId:id,name:manager.name,page:1,hasMore:false,bankInRial:"100",settlementInRial:"30",recordedReturnRial:"0",netRecordedRial:"130",hasConfirmedResources:true,items:[{instructionId:reference,contractId:foreign,caseId:id,purpose:"BankFunding",sourceKind:"Bank",destinationKind:"Brokerage",amountRial:"100",confirmedAtUtc:"2026-12-01T10:00:00Z"}]};}
     if((resourcesRead||profitsReport||profitsRequest)&&p===baseApi+"/monthly-profits?page=1"){reads.push(a+":"+p);body={brokerageId:id,name:manager.name,page:1,hasMore:false,items:[{id:reference,persianYear:1405,persianMonth:8,profitRial:"28",reportedRatePercent:"2.8",reportedAtUtc:"2026-12-01T10:00:00Z",principalInRial:"130",principalReturnRial:"0",netRecordedRial:"130",paymentRequested:requested,paidRial:paid?"28":"0"}]};}
     if(req.method==="POST"&&(profitsReport&&p===baseApi+"/monthly-profits"||profitsRequest&&p===baseApi+"/monthly-profits/"+reference+"/payment-request")){
        let raw="";for await(const chunk of req)raw+=chunk;
        requests.push({path:p,body:raw?JSON.parse(raw):null,actor:a});
        body={id:reference};
     }
   }
   res.writeHead(body===null?404:200,{"content-type":"application/json"});res.end(JSON.stringify(body??{}));
 });
 api.listen(0,"127.0.0.1");await once(api,"listening");
 const probe=httpServer();probe.listen(0,"127.0.0.1");await once(probe,"listening");const port=probe.address().port;await new Promise(r=>probe.close(r));
 const base="http://127.0.0.1:"+port;
 const env={...process.env,NODE_ENV:"production",HOSTNAME:"127.0.0.1",PORT:String(port),NODE_EXTRA_CA_CERTS:cert,
   CHARKHOONE_API_BASE_URL:"https://127.0.0.1:"+api.address().port,CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED:"true",
   CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED:"true",CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED:"true",
   CHARKHOONE_BROKERAGE_EMPLOYEE_AGREEMENTS_WEB_ENABLED:"true",CHARKHOONE_ADMIN_PREVIEW_MODE:"false",CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED:"true",NEXT_TELEMETRY_DISABLED:"1"};
 const child=spawn(process.execPath,[".next/standalone/server.js"],{cwd:process.cwd(),env,stdio:["ignore","pipe","pipe"]});let logs="";
 child.stdout.on("data",d=>logs+=d);child.stderr.on("data",d=>logs+=d);
 let ready=false;
 try{
   for(let i=0;i<60;i++){try{const r=await fetch(base+"/login",{signal:AbortSignal.timeout(1500)});if(r.ok){ready=true;break;}}catch{}await sleep(500);}
   assert(ready,logs.slice(-2000));
   const page="/partner/brokerage/"+id+"/agreements",submit="/partner/brokerage/"+id+"/profit-submit",headers={"x-forwarded-access-token":"broker.token"};
   let r=await fetch(base+page,{headers});assert.equal(r.status,200);let html=await r.text();
   for(const label of ["گردش منابع","عملکرد واقعی ماهانه","دریافت از بانک","دریافت از چارخونه","ثبت عملکرد ماهانه"])assert(html.includes(label),label);
   assert(html.includes("…"+foreign.slice(-8).toUpperCase()));assert(!html.replace(/<script\b[^>]*>[\s\S]*?<\/script>/gi,"").includes(foreign));assert(!html.includes("broker.token"));
   assert.equal((await fetch(base+"/partner/brokerage/"+foreign+"/agreements",{headers})).status,404);
   assert.equal((await fetch(base+page,{headers:{authorization:"Bearer broker.token"}})).status,404);
   const before=reads.length;
   r=await fetch(base+page,{headers:{"x-forwarded-access-token":"employee.token"}});assert.equal(r.status,200);html=await r.text();
   assert(!html.includes("گردش منابع"));assert(!html.includes("ثبت عملکرد ماهانه"));assert.equal(reads.length,before);
   for(const role of ["resource","reporter","requester","none"]){
     r=await fetch(base+page,{headers:{"x-forwarded-access-token":role+".token"}});html=await r.text();
     if(role==="none"){assert.equal(r.status,404);continue;}
     assert.equal(r.status,200);
     assert.equal(html.includes("گردش منابع"),role==="resource");
     assert(html.includes("عملکرد واقعی ماهانه"));
     assert.equal(html.includes(">ثبت عملکرد ماهانه<"),role==="reporter");
     assert.equal(html.includes(">درخواست پرداخت سود<"),role==="requester");
     assert(!html.includes("/reports/brokerage-resources"));assert(!html.includes("/reports/brokerage-monthly-profits"));
     if(role==="reporter")assert(!html.includes("…"+foreign.slice(-8).toUpperCase())); // no individual resource rows
   }
   for(const role of ["resource","reporter","requester"]){
     const home=await fetch(base+"/partner/brokerage/"+id,{headers:{"x-forwarded-access-token":role+".token"}});
     assert.equal(home.status,200);assert((await home.text()).includes("منابع و سود"));
   }
   const report={action:"report",id:reference,persianYear:"۱۴۰۵",persianMonth:"۸",profitRial:"۲۸",reportedRatePercent:"2.8",confirm:"yes"};
   const post=(body,origin="https://char-khoone.ir",h=headers,url=submit)=>fetch(base+url,{method:"POST",headers:{...h,origin},body:new URLSearchParams(body),redirect:"manual"});
   assert.equal((await post(report,"https://wrong.example.invalid")).status,403);
   assert.equal((await post({...report,amount:"900"})).status,400);
   assert.equal((await post({...report,confirm:"no"})).status,400);
   assert.equal(requests.length,0);
   r=await post(report);assert.equal(r.status,303);assert(r.headers.get("location").includes("result=submitted"));
   assert.deepEqual(requests,[{path:baseApi+"/monthly-profits",body:{id:reference,persianYear:1405,persianMonth:8,profitRial:"28",reportedRatePercent:"2.8"}}]);
   r=await fetch(base+page,{headers});html=await r.text();assert(html.includes("درخواست پرداخت سود"));assert(!html.includes("در انتظار تأیید پرداخت"));
   const pay={action:"payment",reportId:reference,confirm:"yes"};
   assert.equal((await post({...pay,amountRial:"28"})).status,400);
   assert.equal((await post(pay,"https://wrong.example.invalid")).status,403);
   assert.equal((await post(pay,"https://char-khoone.ir",{"x-forwarded-access-token":"employee.token"})).status,303);
   assert.equal(requests.length,1);
   r=await post(pay);assert.equal(r.status,303);assert(r.headers.get("location").includes("result=submitted"));
   assert.deepEqual(requests[1],{path:baseApi+"/monthly-profits/"+reference+"/payment-request",body:null});
   const employeeHeaders=(role)=>({"x-forwarded-access-token":role+".token"});
   await post(report,"https://char-khoone.ir",employeeHeaders("resource"));
   await post(pay,"https://char-khoone.ir",employeeHeaders("resource"));
   await post(pay,"https://char-khoone.ir",employeeHeaders("reporter"));
   await post(report,"https://char-khoone.ir",employeeHeaders("requester"));
   assert.equal(requests.length,2);
   const reportOk=await post(report,"https://char-khoone.ir",employeeHeaders("reporter"));assert(reportOk.headers.get("location").includes("result=submitted"));
   const payOk=await post(pay,"https://char-khoone.ir",employeeHeaders("requester"));assert(payOk.headers.get("location").includes("result=submitted"));
   assert.equal(requests[2].actor,"Bearer reporter.token");assert.equal(requests[3].actor,"Bearer requester.token");
   employeeReportRevoked=true;
   const revoked=await post(report,"https://char-khoone.ir",employeeHeaders("reporter"));assert(revoked.headers.get("location").includes("result=error"));
   assert.equal(requests.length,4);

   r=await fetch(base+page,{headers});html=await r.text();assert(html.includes("در انتظار تأیید پرداخت"));assert(!html.includes(">پرداخت تأییدشده<"));assert(!html.includes(">درخواست پرداخت سود<"));
   paid=true;r=await fetch(base+page,{headers});assert((await r.text()).includes(">پرداخت تأییدشده<"));
   const adminPage="/admin/partners/brokerage-resources?partner="+id;
   r=await fetch(base+adminPage,{headers:{authorization:"Bearer admin.token"}});assert.equal(r.status,200);html=await r.text();
   for(const label of ["منابع و سود کارگزاری","گردش منابع","عملکرد واقعی ماهانه","پرداخت تأییدشده"])assert(html.includes(label),label);
   assert(!html.includes("profit-submit"));assert(!html.includes("ثبت عملکرد ماهانه"));
   assert(reads.includes("/api/v1/admin/brokerages/"+id+"/resources?page=1"));
   assert(reads.includes("/api/v1/admin/brokerages/"+id+"/monthly-profits?page=1"));
   const adminReads=reads.length;
   r=await fetch(base+adminPage,{headers:{authorization:"Bearer employee.token"}});html=await r.text();assert(!html.includes("گردش منابع"));assert.equal(reads.length,adminReads);
   for(const kind of ["brokerage-resources","brokerage-monthly-profits"]){
     const managerExport="/partner/brokerage/"+id+"/reports/"+kind,adminExport="/admin/partners/brokerage-resources/"+id+"/reports/"+kind;
     const check=async(path,h)=>{const ex=await fetch(base+path,{headers:h});assert.equal(ex.status,200);assert.equal(ex.headers.get("cache-control"),"private, no-store");assert.match(ex.headers.get("content-disposition"),/attachment/);assert.match(ex.headers.get("content-type"),/spreadsheetml/);assert.equal(new DataView(await ex.arrayBuffer()).getUint32(0,true),0x04034b50);};
     await check(managerExport,headers);await check(adminExport,{authorization:"Bearer admin.token"});
     assert.equal((await fetch(base+managerExport+"?not_allowed=1",{headers})).status,400);
     assert.equal((await fetch(base+managerExport,{headers:{"x-forwarded-access-token":"employee.token"}})).status,404);
     assert.equal((await fetch(base+adminExport,{headers:{authorization:"Bearer employee.token"}})).status,403);
     exportTooLarge=true;
     assert.equal((await fetch(base+managerExport,{headers})).status,409);
     assert.equal((await fetch(base+adminExport,{headers:{authorization:"Bearer admin.token"}})).status,409);
     exportTooLarge=false;
   }

 }finally{child.kill();await new Promise(r=>api.close(r));rmSync(tmp,{recursive:true,force:true});}
});
