import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { parseResourcesPage,parseMonthlyProfitPage,parseProfitMutation,profitMutationPath,adminBrokerageProfitReadAllowed,parseEmployeeProfitCapabilities,hasEmployeeProfitAccess } from "../src/lib/brokerageProfitData.ts";
const own="11111111-1111-4111-8111-111111111111",foreign="22222222-2222-4222-8222-222222222222",contract="33333333-3333-4333-8333-333333333333";
const row={instructionId:foreign,contractId:contract,caseId:own,purpose:"BankFunding",sourceKind:"Bank",destinationKind:"Brokerage",amountRial:"100",confirmedAtUtc:"2026-12-01T10:00:00+00:00"};
const resources={brokerageId:own,name:"کارگزاری",bankInRial:"100",settlementInRial:"10",recordedReturnRial:"5",netRecordedRial:"105",hasConfirmedResources:true,page:1,hasMore:false,items:[row]};
const monthly={id:foreign,persianYear:1405,persianMonth:8,profitRial:"28",reportedRatePercent:"2.8",reportedAtUtc:"2026-12-01T10:00:00Z",principalInRial:"100",principalReturnRial:"10",netRecordedRial:"90",paymentRequested:true,paidRial:"0"};
const reports={brokerageId:own,name:"کارگزاری",page:1,hasMore:false,items:[monthly]};
test("exact resources scoped read and arithmetic; no invented balance or private fields",()=>{
  assert.deepEqual(parseResourcesPage({...resources,availableBalance:"100000"},own,1),resources);
  for(const changed of [{brokerageId:foreign},{page:2},{netRecordedRial:"106"},{bankInRial:"100.0"},{hasConfirmedResources:false},{items:[row,row]},{items:[{...row,sourceKind:"CharKhooneSettlement"}]},{items:[{...row,contractId:null}]},{items:[{...row,amountRial:"101"}]}]){
    assert.equal(parseResourcesPage({...resources,...changed},own,1),null);
  }
  assert.ok(parseResourcesPage({...resources,bankInRial:"0",settlementInRial:"0",recordedReturnRial:"0",netRecordedRial:"0",hasConfirmedResources:false,items:[]},own,1));
  assert.ok(parseResourcesPage({...resources,recordedReturnRial:"115",netRecordedRial:"-5"},own,1));
});
test("monthly report is scoped and payment requested differs from actually paid",()=>{
  assert.deepEqual(parseMonthlyProfitPage(reports,own,1),reports);
  assert.ok(parseMonthlyProfitPage({...reports,items:[{...monthly,profitRial:"-25",reportedRatePercent:"-0.1234",paymentRequested:false}]},own,1));
  for (const changed of [{profitRial:"2.8"},{persianMonth:13},{paymentRequested:false,paidRial:"5"},{paidRial:"29"},{profitRial:"0"},{reportedRatePercent:"10000.0001"},{netRecordedRial:"89"}]){
    assert.equal(parseMonthlyProfitPage({...reports,items:[{...monthly,...changed}]},own,1),null);
  }
  assert.equal(parseMonthlyProfitPage({...reports,items:[monthly,{...monthly,id:contract}]},own,1),null);
});
const form=(obj)=>{const f=new FormData();for(const [k,v] of Object.entries(obj))f.append(k,v);return f;};
const reportForm={action:"report",id:foreign,persianYear:"۱۴۰۵",persianMonth:"۸",profitRial:"−۲۸",reportedRatePercent:"-٢٫٨",confirm:"yes"};
test("report form normalizes local digits and rejects ambiguous or overbound fields",()=>{
  const parsed=parseProfitMutation(form(reportForm));
  assert.deepEqual(parsed,{action:"report",input:{id:foreign,persianYear:1405,persianMonth:8,profitRial:"-28",reportedRatePercent:"-2.8"}});
  assert.equal(profitMutationPath(own,parsed),"/api/v1/brokerages/"+own+"/monthly-profits");
  assert.ok(parseProfitMutation(form({...reportForm,profitRial:"0",reportedRatePercent:""})));
  for(const changed of [{profitRial:"1e6"},{profitRial:"1.2"},{profitRial:"123456789012345678901"},{profitRial:"-0"},{reportedRatePercent:"10000.0001"},{reportedRatePercent:"0.00001"},{persianMonth:"۱۳"},{confirm:"no"},{brokerageId:own}]){
    assert.equal(parseProfitMutation(form({...reportForm,...changed})),null);
  }
  const repeated=form(reportForm);repeated.append("profitRial","100");assert.equal(parseProfitMutation(repeated),null);
});
test("payment request takes only exact report ID and confirmation; no client-supplied amount, account or source",()=>{
  const obj={action:"payment",reportId:foreign,confirm:"yes"};
  const parsed=parseProfitMutation(form(obj));
  assert.deepEqual(parsed,{action:"payment",reportId:foreign});
  assert.equal(profitMutationPath(own,parsed),"/api/v1/brokerages/"+own+"/monthly-profits/"+foreign+"/payment-request");
  for(const field of ["amountRial","account","source","partner","id"])assert.equal(parseProfitMutation(form({...obj,[field]:"1"})),null);
  assert.equal(profitMutationPath("invalid",parsed),null);
});
test("admin allowlist permits exact read paths and one valid page only",()=>{
  const target=new URL("https://api.example/api/v1/admin/brokerages/"+own+"/resources?page=1");
  assert.ok(adminBrokerageProfitReadAllowed(target,{}));
  assert.ok(adminBrokerageProfitReadAllowed(new URL(target.href.replace("resources","monthly-profits")),{}));
  assert.equal(adminBrokerageProfitReadAllowed(target,{method:"POST"}),false);
  assert.equal(adminBrokerageProfitReadAllowed(target,{body:"{}"}),false);
  for(const raw of [target.href.replace("page=1","page=1&page=2"),target.href.replace("page=1","page=1&brokerageId="+foreign),target.href.replace("page=1","page=10001"),target.href.replace(own,"00000000-0000-0000-0000-000000000000"),target.href.replace("resources","monthly-profits/payment-request")]){
    assert.equal(adminBrokerageProfitReadAllowed(new URL(raw),{}),false);
  }
});
test("scoped server transport and mutation route do not use browser token or direct provider methods",()=>{
  const read=file=>readFileSync(new URL(file,import.meta.url),"utf8");
  const api=read("../src/app/partner/brokerage/profitApi.ts"),route=read("../src/app/partner/brokerage/[id]/profit-submit/route.ts");
  assert.match(route,/request.headers.get\("origin"\)!==BROKERAGE_PROFIT_ORIGIN/);
  assert.match(route,/parseProfitMutation\(form\)/);
  assert.match(route,/length>4096/);
  assert.match(api,/brokerageAuthorization\(ingress,development/);
  assert.match(api,/redirect:"error"/);
  assert.match(api,/cache:"no-store"/);
  assert.doesNotMatch(api,/localStorage|\/settle|\/transfer|provider/);
  const partner=read("../src/app/partner/brokerage/[id]/agreements/page.tsx");
  assert.match(partner,/readResource\?readResources/);
  assert.match(partner,/readProfit\?readMonthlyProfit/);
  const admin=read("../src/app/admin/partners/brokerage-resources/page.tsx");
  assert.match(admin,/readAdminPanelAccess\(\)/);
  assert.doesNotMatch(admin,/manager\b|canSubmit|canRequestPayment|method="post"/);
});

test("aggregate resource and profit export uses exact scope and text-only cells; never silently truncated",async()=>{
  const {register}=await import("node:module");
  const loader='export async function resolve(specifier,context,nextResolve){try{return await nextResolve(specifier,context)}catch(e){if(e.code==="ERR_MODULE_NOT_FOUND"&&specifier.startsWith("./")&&context.parentURL?.includes("/src/lib/"))return nextResolve(specifier+".ts",context);throw e}}';
  register("data:text/javascript,"+encodeURIComponent(loader),import.meta.url);
  const {parseScopedReport,fetchScopedReport,reportDownload}=await import("../src/lib/scopedReportExport.ts");
  const raw={scopeId:own,report:"brokerage-resources",rows:[[foreign,contract,"BankFunding","Bank","Brokerage","12345678901234567890","2026-12-01T10:00:00Z"]]};
  assert.deepEqual(parseScopedReport(raw,"brokerage-resources",own).rows[0].slice(0,6),[foreign,contract,"دریافت از بانک","بانک","کارگزاری","12345678901234567890"]);
  assert.equal(parseScopedReport(raw,"brokerage-resources",foreign),null);
  assert.equal(parseScopedReport({...raw,hasMore:true},"brokerage-resources",own),null);
  assert.equal(parseScopedReport({...raw,rows:Array(10001).fill(raw.rows[0])},"brokerage-resources",own),null);
  for (const [index,value] of [[0,"=HYPERLINK(1)"],[3,"CharKhooneSettlement"],[5,"=SUM(1,2)"]]){
    const cells=[...raw.rows[0]];cells[index]=value;
    assert.equal(parseScopedReport({...raw,rows:[cells]},"brokerage-resources",own),null);
  }
  const profitRaw={scopeId:own,report:"brokerage-monthly-profits",rows:[["1405","8","-20","-1.25","200","25","175","2026-12-01T10:00:00+00:00","not_requested","0"]]};
  assert.ok(parseScopedReport(profitRaw,"brokerage-monthly-profits",own));
  assert.equal(parseScopedReport({...profitRaw,rows:[["1405","8","-20","","200","25","175","2026-12-01T10:00:00Z","requested","0"]]},"brokerage-monthly-profits",own),null);
  const response=reportDownload(profitRaw,"brokerage-monthly-profits",own);
  assert.equal(response.status,200);
  const bytes=new Uint8Array(await response.arrayBuffer()),view=new DataView(bytes.buffer);let i=0,files={};
  while(view.getUint32(i,true)===0x04034b50){const size=view.getUint32(i+18,true),len=view.getUint16(i+26,true);const name=new TextDecoder().decode(bytes.slice(i+30,i+30+len));files[name]=new TextDecoder().decode(bytes.slice(i+30+len,i+30+len+size));i+=30+len+size;}
  const sheet=files["xl/worksheets/sheet1.xml"];
  assert(sheet.includes('rightToLeft="1"'));assert(sheet.includes("درخواست ثبت نشده"));assert(sheet.includes('<t xml:space="preserve">-20</t>'));assert(!sheet.includes("<f>"));assert(!sheet.includes("<v>"));
  const ctx={enabled:true,authorization:"Bearer x.y.z",base:"https://api.example.test",allowLocalHttp:false};
  for(const [kind,path,body] of [["brokerage-resources","resources",raw],["brokerage-monthly-profits","monthly-profits",profitRaw]]){
    const fetched=await fetchScopedReport(ctx,kind,own,async(url,init)=>{assert.equal(url.pathname,"/api/v1/brokerages/"+own+"/"+path+"/export");assert.equal(init.method,"GET");assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");return new Response(JSON.stringify(body));});
    assert.equal(fetched.status,200);assert.equal(fetched.headers.get("cache-control"),"private, no-store");
    assert.equal((await fetchScopedReport(ctx,kind,own,async()=>new Response(null,{status:409}))).status,409);
    assert.equal((await fetchScopedReport({...ctx,enabled:false},kind,own,async()=>assert.fail("no request"))).status,404);
  }
  const admin=new URL("https://api.example.test/api/v1/admin/brokerages/"+own+"/resources/export");
  assert.ok(adminBrokerageProfitReadAllowed(admin,{}));
  assert.equal(adminBrokerageProfitReadAllowed(new URL(admin+"?page=1"),{}),false);
  assert.equal(adminBrokerageProfitReadAllowed(admin,{method:"POST"}),false);
});

test("employee capability envelope must match exact brokerage and independent boolean grants",()=>{
 const raw={brokerageId:own,resourcesRead:false,profitsReport:true,profitsRequest:false};
 assert.deepEqual(parseEmployeeProfitCapabilities(raw,own),raw);
 assert.equal(parseEmployeeProfitCapabilities(raw,foreign),null);
 assert.equal(parseEmployeeProfitCapabilities({...raw,agreementReadAvailable:true},own),null);
 assert.equal(parseEmployeeProfitCapabilities({...raw,profitsReport:"true"},own),null);
 assert.ok(hasEmployeeProfitAccess(raw));
 assert.equal(hasEmployeeProfitAccess({...raw,profitsReport:false}),false);
});
