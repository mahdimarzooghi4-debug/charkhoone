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
