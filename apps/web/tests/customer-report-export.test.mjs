import {test} from 'node:test';
import assert from 'node:assert/strict';
import {createCustomerReportXlsx} from '../src/lib/customerReportXlsx.ts';
const report={kind:'finance',title:'گزارش دریافت و پرداخت',scope:'همین صفحه',headers:['شناسه','مبلغ (ریال)','وضعیت'],rows:[['44444444-4444-4444-8444-444444444444','123456789012345678901234567890','=HYPERLINK("https://invalid.example", "x")'],['abc','0','نیازمند تطبیق مالی']]};
test('valid ZIP structure, inline text preserves exact money and cannot create formulas',()=>{
 const bytes=createCustomerReportXlsx(report,'۱۴۰۵/۱۰/۳');const v=new DataView(bytes.buffer);let i=0,files={};
 while(v.getUint32(i,true)===0x04034b50){const size=v.getUint32(i+18,true),len=v.getUint16(i+26,true);const name=new TextDecoder().decode(bytes.slice(i+30,i+30+len));files[name]=new TextDecoder().decode(bytes.slice(i+30+len,i+30+len+size));i+=30+len+size;}
 assert.equal(v.getUint32(i,true),0x02014b50);assert.equal(v.getUint32(bytes.length-22,true),0x06054b50);assert.equal(Object.keys(files).length,5);
 const sheet=files['xl/worksheets/sheet1.xml'];assert(sheet.includes('rightToLeft="1"'));assert(sheet.includes('123456789012345678901234567890'));assert(sheet.includes('=HYPERLINK(&quot;'));assert(!sheet.includes('<f>'));assert(!sheet.includes('<hyperlink'));assert(sheet.includes('نیازمند تطبیق مالی'));assert(sheet.includes('<c r="B7"><v>0</v></c>'));
 assert.throws(()=>createCustomerReportXlsx({...report,rows:[['bad']]},'today'));
});

test("scoped reports bind response to exact partner, reject malformed or partial envelopes, and mask identifiers",async()=>{
 const {register}=await import("node:module");
 const loader='export async function resolve(specifier,context,nextResolve){try{return await nextResolve(specifier,context)}catch(e){if(e.code==="ERR_MODULE_NOT_FOUND"&&specifier.startsWith("./")&&context.parentURL?.includes("/src/lib/"))return nextResolve(specifier+".ts",context);throw e}}';
 register("data:text/javascript,"+encodeURIComponent(loader),import.meta.url);
 const {parseScopedReport,fetchScopedReport}=await import("../src/lib/scopedReportExport.ts");
 const scope="11111111-1111-4111-8111-111111111111",foreign="22222222-2222-4222-8222-222222222222";
 const raw={scopeId:scope,report:"bank-funding",rows:[["••••1234","1000","2026-12-27T00:00:00Z","2026-12-27T00:00:00Z","PendingReconciliation"]]};
 assert.equal(parseScopedReport(raw,"bank-funding",scope).rows[0][0],"••••1234");
 assert.equal(parseScopedReport(raw,"bank-funding",foreign),null);
 assert.equal(parseScopedReport({...raw,hasMore:true},"bank-funding",scope),null);
 assert.equal(parseScopedReport({...raw,rows:[["••••1234","=SUM(1,2)","2026-12-27T00:00:00Z","2026-12-27T00:00:00Z","PendingReconciliation"]]},"bank-funding",scope),null);
 const ctx={enabled:true,authorization:"Bearer x.y.z",base:"https://api.example.test",allowLocalHttp:false};
 const ok=await fetchScopedReport(ctx,"bank-funding",scope,async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/partners/banks/"+scope+"/funding-evidence/export");assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");
   return new Response(JSON.stringify(raw));});
 assert.equal(ok.status,200);assert.equal(ok.headers.get("cache-control"),"private, no-store");assert.match(ok.headers.get("content-type"),/spreadsheetml/);
 const tooLarge=await fetchScopedReport(ctx,"bank-funding",scope,async()=>new Response(null,{status:409}));
 assert.equal(tooLarge.status,409);assert.doesNotMatch(tooLarge.headers.get("content-type"),/spreadsheetml/);
 const denied=await fetchScopedReport({...ctx,enabled:false},"bank-funding",scope,async()=>assert.fail("no request"));assert.equal(denied.status,404);
 const directory={scopeId:"admin",report:"admin-users",rows:[["مدیر","","","••••1234","platform-admin","active",""],["","","","••••","unknown","inactive",""]]};
 const exportedDirectory=parseScopedReport(directory,"admin-users","admin");
 assert.equal(exportedDirectory.rows[0][2],"مدیر چارخونه");
 assert.equal(exportedDirectory.rows[1][2],"نقش تأیید نشده");
 assert.equal(parseScopedReport({...directory,rows:Array(101).fill(directory.rows[0])},"admin-users","admin"),null);
});
