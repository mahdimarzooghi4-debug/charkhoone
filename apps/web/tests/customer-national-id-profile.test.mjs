import assert from "node:assert/strict";
import test from "node:test";
import { normalizeCustomerNationalId, parseCustomerNationalId, customerAvatarDataUrl } from "../src/lib/customerNationalIdData.ts";
test("profile accepts normalized valid ID, rejects invalid and never accepts raw readback",()=>{
 for(const value of ["1234567891","۱۲۳۴۵۶۷۸۹۱","١٢٣٤٥٦٧٨٩١"])assert.equal(normalizeCustomerNationalId(value),"1234567891");
 for(const value of ["1234567890","1111111111","12345",null,"1234-567891"])assert.equal(normalizeCustomerNationalId(value),null);
 assert.equal(parseCustomerNationalId({saved:true,nationalIdMasked:"1234567891",verified:true,canSave:true}),null);
 assert.equal(parseCustomerNationalId({saved:true,nationalIdMasked:"••••••7891",verified:false,canSave:true})?.verified,false);
 assert.equal(parseCustomerNationalId({saved:false,nationalIdMasked:null,verified:true,canSave:true}),null);
});
test("profile avatar rejects remote addresses and non-image data",()=>{
 assert.equal(customerAvatarDataUrl("https://example.invalid/avatar"),null);
 assert.equal(customerAvatarDataUrl("data:image/svg+xml;base64,AAA="),null);
 assert.equal(customerAvatarDataUrl("data:image/png;base64,AAA="),"data:image/png;base64,AAA=");
});
