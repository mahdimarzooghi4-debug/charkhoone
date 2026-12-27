import test from "node:test";
import assert from "node:assert/strict";
import {parseBulkBeneficiaries} from "../src/lib/organizationBeneficiaryRoster.ts";
test("bulk paste preserves leading zeroes, Persian names and duplicates; reports conflicting name",()=>{
 const id="0071234561", persian=id.replace(/[0-9]/g,x=>"۰۱۲۳۴۵۶۷۸۹"[Number(x)]);
 const result=parseBulkBeneficiaries("\uFEFFنام,نام خانوادگی,کد ملی\r\nمریم,احمدی,"+id+"\nمریم,احمدی,\""+persian+"\"\nعلی,رضایی,"+id+"\ninvalid");
 assert.deepEqual(result.members,[{firstName:"مریم",lastName:"احمدی",nationalId:id}]);assert.deepEqual(result.invalidRows,[4,5]);assert.equal(result.duplicateCount,1);
 assert.equal(parseBulkBeneficiaries(Array(501).fill("مریم\tاحمدی\t"+id).join("\n")).tooMany,true);
});
