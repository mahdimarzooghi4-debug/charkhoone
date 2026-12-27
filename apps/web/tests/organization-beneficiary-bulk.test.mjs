import test from "node:test";
import assert from "node:assert/strict";
import {parseBulkBeneficiaries,parseBeneficiaryForm,normalizeBeneficiaryMobile} from "../src/lib/organizationBeneficiaryRoster.ts";
test("bulk paste preserves leading zeroes, Persian names, mobile and duplicates; reports conflicting input",()=>{
 const id="0071234561",mobile="09121234567", persian=id.replace(/[0-9]/g,x=>"۰۱۲۳۴۵۶۷۸۹"[Number(x)]);
 const result=parseBulkBeneficiaries("\uFEFFنام,نام خانوادگی,کد ملی,موبایل\r\nمریم,احمدی,"+id+","+mobile+"\nمریم,احمدی,\""+persian+"\",۰۹۱۲۱۲۳۴۵۶۷\nعلی,رضایی,"+id+","+mobile+"\ninvalid");
 assert.deepEqual(result.members,[{firstName:"مریم",lastName:"احمدی",nationalId:id,mobile}]);assert.deepEqual(result.invalidRows,[4,5]);assert.equal(result.duplicateCount,1);
 assert.equal(parseBulkBeneficiaries(Array(501).fill("مریم\tاحمدی\t"+id+"\t"+mobile).join("\n")).tooMany,true);
 assert.deepEqual(parseBulkBeneficiaries("مریم,احمدی,"+id+","+mobile+"\nمریم,احمدی,"+id+",09121234568").invalidRows,[2]);
 assert.equal(normalizeBeneficiaryMobile("+989121234567"),mobile);
 const form=new FormData();for(const [k,v] of Object.entries({action:"add",confirm:"true",firstName:"مریم",lastName:"احمدی",nationalId:id,mobile}))form.set(k,v);
 assert.deepEqual(parseBeneficiaryForm(form),{action:"add",firstName:"مریم",lastName:"احمدی",nationalId:id,mobile});
 form.delete("mobile");assert.equal(parseBeneficiaryForm(form),null);
});
