import test from "node:test";
import assert from "node:assert/strict";
import {normalizeOrganizationCode,parseLinkPreview,parseAccountLinks} from "../src/lib/customerOrganizationLinks.ts";
import {accountLinkStatusLabel} from "../src/lib/organizationBeneficiaryRoster.ts";
const organizationId="11111111-1111-4111-8111-111111111111",id="22222222-2222-4222-8222-222222222222";
const preview={organizationId,organizationName:"سازمان نمونه",organizationCode:3000001};
test("customer account parses only exact organization preview and own link projection",()=>{
 assert.equal(normalizeOrganizationCode("۳۰۰۰۰۰۱"),3000001);
 assert.equal(normalizeOrganizationCode("1e3"),null);assert.equal(normalizeOrganizationCode("2147483648"),null);
 assert.deepEqual(parseLinkPreview(preview,3000001),preview);assert.equal(parseLinkPreview(preview,3000002),null);
 assert.equal(parseLinkPreview({...preview,nationalId:"0000000000"}),null);
 const item={...preview,id,current:true,consentedAtUtc:"2026-12-27T00:00:00Z"};
 assert.deepEqual(parseAccountLinks({items:[item]}),[item]);
 assert.equal(parseAccountLinks({items:[item,item]}),null);
 assert.equal(parseAccountLinks({items:[{...item,userId:id}]}),null);
 assert.equal(accountLinkStatusLabel("Pending"),"در انتظار تأیید فرد");
 assert.equal(accountLinkStatusLabel("Linked"),"ارتباط تأییدشده");
});
