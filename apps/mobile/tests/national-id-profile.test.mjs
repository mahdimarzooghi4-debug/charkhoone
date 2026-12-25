import assert from "node:assert/strict";
import test from "node:test";
import { normalizeNationalId,parseCustomerNationalId } from "../src/api/nationalIdData.ts";
test("normalizes Persian and Arabic numerals, verifies checksum, rejects repeated/invalid code",()=>{
  for(const input of ["1234567891","۱۲۳۴۵۶۷۸۹۱","١٢٣٤٥٦٧٨٩١"," 1234567891 "])assert.equal(normalizeNationalId(input),"1234567891");
  for(const input of ["1234567890","1111111111","1234","1234-567891","123456789a"])assert.equal(normalizeNationalId(input),null);
});
test("readback only accepts masked profile state, no inferred proof",()=>{
  assert.deepEqual(parseCustomerNationalId({saved:true,nationalIdMasked:"••••••7891",verified:false,canSave:true}),{saved:true,nationalIdMasked:"••••••7891",verified:false,canSave:true});
  assert.throws(()=>parseCustomerNationalId({saved:true,nationalIdMasked:"1234567891",verified:true,canSave:true}));
  assert.throws(()=>parseCustomerNationalId({saved:false,nationalIdMasked:null,verified:true,canSave:true}));
});
