import test from "node:test";
import assert from "node:assert/strict";
import {register} from "node:module";
import {displayMoneyRial} from "../src/lib/partnerMoneyDisplay.ts";
import {parseConfirmedPaymentPage,parseConfirmedPaymentExport,confirmedPaymentPath,adminConfirmedReadAllowed} from "../src/lib/confirmedPaymentData.ts";
const own="11111111-1111-4111-8111-111111111111",foreign="22222222-2222-4222-8222-222222222222",reference="33333333-3333-4333-8333-333333333333";
const row={id:foreign,caseReference:reference,contractId:own,purpose:"BankFunding",sourceKind:"Bank",destinationKind:"Brokerage",amountRial:"100",currency:"IRR",confirmedAtUtc:"2026-12-01T10:00:00+00:00"};
const page={scopeId:own,page:1,pageSize:25,hasMore:false,items:[row]};
const organizationRow={...row,contractId:null,purpose:"OrganizationShare",sourceKind:"Organization",destinationKind:"CharKhooneSettlement"};
test("confirmed history parser requires exact scope, verified direction, whole-rial amount, references and unique ids",()=>{
  assert.deepEqual(parseConfirmedPaymentPage(page,"bank",own,1),page);
  assert.equal(parseConfirmedPaymentPage(page,"bank",foreign,1),null);
  for(const changed of [{page:2},{pageSize:20},{hasMore:true},{items:[row,row]},{items:[{...row,currency:"USD"}]},{items:[{...row,amountRial:"1.2"}]},{items:[{...row,sourceKind:"Tenant"}]},{items:[{...row,caseReference:null}]},{items:[{...row,purpose:"MembershipFee",sourceKind:"Tenant",destinationKind:"CharKhooneRevenue"}]}]){
    assert.equal(parseConfirmedPaymentPage({...page,...changed},"bank",own,1),null);
  }
  assert.ok(parseConfirmedPaymentPage({...page,items:[{...row,purpose:"TenantMonthly",sourceKind:"Tenant",destinationKind:"CharKhooneSettlement"}]},"bank",own,1));
  assert.deepEqual(parseConfirmedPaymentPage({...page,items:[]},"bank",own,1).items,[]);
});
test("organization history accepts only own consent-linked OrganizationShare with null contract; admin sees all, no fake aggregate contract",()=>{
  const org={...page,items:[organizationRow]};
  assert.deepEqual(parseConfirmedPaymentPage(org,"organization",own,1),org);
  assert.equal(parseConfirmedPaymentPage({...org,items:[{...organizationRow,contractId:foreign}]},"organization",own,1),null);
  assert.equal(parseConfirmedPaymentPage({...org,items:[row]},"organization",own,1),null);
  assert.equal(parseConfirmedPaymentPage({...org,items:[{...organizationRow,caseReference:null}]},"organization",own,1),null);
  const profit={...row,caseReference:null,contractId:null,purpose:"BrokerageMonthlyProfitReturn",sourceKind:"Brokerage",destinationKind:"CharKhooneSettlement"};
  assert.ok(parseConfirmedPaymentPage({...page,scopeId:null,items:[profit]},"admin",null,1));
  assert.equal(parseConfirmedPaymentPage({...page,scopeId:null,items:[{...profit,contractId:foreign}]},"admin",null,1),null);
  assert.equal(parseConfirmedPaymentPage(page,"admin",null,1),null);
});
test("exact read-only BFF allowlist for admin and scoped path formation",()=>{
  assert.equal(confirmedPaymentPath("bank",own,1),"/api/v1/partners/banks/"+own+"/confirmed-payments?page=1");
  assert.equal(confirmedPaymentPath("organization",own,null),"/api/v1/partners/organizations/"+own+"/confirmed-payments/export");
  assert.equal(confirmedPaymentPath("admin",null,1),"/api/v1/admin/confirmed-payments?page=1");
  assert.equal(confirmedPaymentPath("admin",own,1),null);
  assert.equal(confirmedPaymentPath("bank",own,10001),null);
  const url=new URL("https://api.example/api/v1/admin/confirmed-payments?page=1");
  assert.ok(adminConfirmedReadAllowed(url,{}));assert.equal(adminConfirmedReadAllowed(url,{method:"POST"}),false);
  assert.equal(adminConfirmedReadAllowed(new URL(url+"&page=2"),{}),false);
  assert.equal(adminConfirmedReadAllowed(new URL(url+"&scopeId="+own),{}),false);
  assert.ok(adminConfirmedReadAllowed(new URL("https://api.example/api/v1/admin/confirmed-payments/export"),{}));
});
const exportRows=[[reference,own,"BankFunding","Bank","Brokerage","12345678901234567890","2026-12-01T10:00:00Z"]];
const rawExport={scopeId:own,report:"bank-confirmed-payments",rows:exportRows};
test("export scope exact and cap 10000 complete results only; reject malformed route and formulas",()=>{
  const parsed=parseConfirmedPaymentExport(rawExport,"bank",own);
  assert.equal(parsed[0][0],reference);assert.equal(parsed[0][5],"12345678901234567890");
  assert.equal(parseConfirmedPaymentExport(rawExport,"bank",foreign),null);
  assert.equal(parseConfirmedPaymentExport({...rawExport,rows:Array(10001).fill(exportRows[0])},"bank",own),null);
  assert.equal(parseConfirmedPaymentExport({...rawExport,hasMore:true},"bank",own),null);
  assert.equal(parseConfirmedPaymentExport({...rawExport,rows:[[reference,own,"BankFunding","Bank","Brokerage","=SUM(1,2)","2026-12-01T10:00:00Z"]]},"bank",own),null);
  assert.ok(parseConfirmedPaymentExport({scopeId:null,report:"admin-confirmed-payments",rows:[["","","BrokerageMonthlyProfitReturn","Brokerage","CharKhooneSettlement","28","2026-12-01T10:00:00Z"]]},"admin",null));
  assert.ok(parseConfirmedPaymentExport({scopeId:own,report:"organization-confirmed-payments",rows:[[reference,"","OrganizationShare","Organization","CharKhooneSettlement","28","2026-12-01T10:00:00Z"]]},"organization",own));
});
test("server GET only scoped transport rejects unsafe origin, no credentials and 409 rather than partial spreadsheet",async()=>{
  const loader='export async function resolve(specifier,context,nextResolve){try{return await nextResolve(specifier,context)}catch(e){if(e.code==="ERR_MODULE_NOT_FOUND"&&specifier.startsWith("./")&&context.parentURL?.includes("/src/lib/"))return nextResolve(specifier+".ts",context);throw e}}';register("data:text/javascript,"+encodeURIComponent(loader),import.meta.url);
  const {readConfirmedPayments,exportConfirmedPayments}=await import("../src/lib/confirmedPaymentTransport.ts");
  const ctx={enabled:true,authorization:"Bearer x.y.z",base:"https://api.example.test",allowLocalHttp:false};
  const parsed=await readConfirmedPayments(ctx,"bank",own,1,async(url,init)=>{assert.equal(url.pathname,"/api/v1/partners/banks/"+own+"/confirmed-payments");assert.equal(url.search,"?page=1");assert.equal(init.method,"GET");assert.equal(init.redirect,"error");assert.equal(init.cache,"no-store");return new Response(JSON.stringify(page));});
  assert.deepEqual(parsed,page);
  assert.equal(await readConfirmedPayments({...ctx,authorization:null},"bank",own,1,async()=>assert.fail("no request")),null);
  assert.equal(await readConfirmedPayments({...ctx,base:"http://unsafe.internal"},"bank",own,1,async()=>assert.fail("no request")),null);
  assert.equal((await exportConfirmedPayments(ctx,"bank",own,async()=>new Response(null,{status:409}))).status,409);
  const ex=await exportConfirmedPayments(ctx,"bank",own,async(url,init)=>{assert.equal(url.pathname,"/api/v1/partners/banks/"+own+"/confirmed-payments/export");assert.equal(init.method,"GET");return new Response(JSON.stringify(rawExport));});
  assert.equal(ex.status,200);assert.equal(ex.headers.get("cache-control"),"private, no-store");assert.match(ex.headers.get("content-type"),/spreadsheetml/);
  const bytes=new Uint8Array(await ex.arrayBuffer()),view=new DataView(bytes.buffer);let i=0,files={};
  while(view.getUint32(i,true)===0x04034b50){const size=view.getUint32(i+18,true),len=view.getUint16(i+26,true);const name=new TextDecoder().decode(bytes.slice(i+30,i+30+len));files[name]=new TextDecoder().decode(bytes.slice(i+30+len,i+30+len+size));i+=30+len+size;}
  const sheet=files["xl/worksheets/sheet1.xml"];assert(sheet.includes("12345678901234567890"));assert(!sheet.includes("<f>"));assert(!sheet.includes("<v>"));assert(sheet.includes('rightToLeft="1"'));
});

test("money display uses exact تومان only when whole-rial conversion is divisible; otherwise preserve ریال",()=>{
 assert.equal(displayMoneyRial("100"),"۱۰ تومان");
 assert.equal(displayMoneyRial("101"),"۱۰۱ ریال");
 assert.equal(displayMoneyRial("-12000").replace(/\p{Cf}/gu,""),"−۱٬۲۰۰ تومان");
 assert(displayMoneyRial("123456789012345678901").endsWith(" ریال"));
});
