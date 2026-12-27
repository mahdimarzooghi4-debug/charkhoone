import test from "node:test";
import assert from "node:assert/strict";
import {parseBulkBeneficiaries} from "../src/lib/organizationBeneficiaryRoster.ts";
test("bulk paste preserves leading zeros, normalizes Persian digits and deduplicates",()=>{
 const valid="0071234561", persian=valid.replace(/[0-9]/g,x=>"۰۱۲۳۴۵۶۷۸۹"[Number(x)]);
 const result=parseBulkBeneficiaries("\uFEFFکد ملی\r\n"+valid+"\n\""+persian+"\"\ninvalid");
 assert.deepEqual(result.ids,[valid]);assert.deepEqual(result.invalidRows,[4]);assert.equal(result.duplicateCount,1);
 assert.equal(parseBulkBeneficiaries(Array(501).fill(valid).join("\n")).tooMany,true);
});
