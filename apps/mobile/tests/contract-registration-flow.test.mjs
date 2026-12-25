import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { contractReviewRows } from "../src/pdf/contractReviewData.ts";
import { acceptContractPdfMessage } from "../src/pdf/contractPdfTypes.ts";
import { parseContractRegistration, parseCustomerDraft } from "../src/api/contractRegistrationData.ts";

const read = file => readFileSync(new URL(file, import.meta.url), "utf8");

test("registration review keeps the original 13 digit tracking code and all known fields with provenance", () => {
  const draft = acceptContractPdfMessage(JSON.stringify({kind:"contract-pdf-draft",fields:{
    trackingCode:{value:"0100000000007",page:1}, owner:{value:"مالک نمونه",page:1},
    depositRial:{value:"9007199254740993000",page:2},rentRial:{value:"0",page:2},plate:{value:"21-3",page:1}
  }}));
  const rows = contractReviewRows(draft);
  assert.deepEqual(rows.map(row => row.field), ["trackingCode","owner","tenant","start","end","depositRial","rentRial","address","postalCode","plate","unit"]);
  assert.deepEqual(rows[0],{field:"trackingCode",value:"0100000000007",page:1});
  assert.deepEqual(rows[2],{field:"tenant",value:"",page:null});
  assert.equal(rows.find(row=>row.field==="depositRial").value,"9٬007٬199٬254٬740٬993٬000");
  assert.equal(rows.find(row=>row.field==="rentRial").value,"0");
  assert.equal(rows.find(row=>row.field==="plate").value,"21-3");
  assert.equal(draft.depositRial.value,"9007199254740993000");
});

test("registration review never repairs missing, malformed or wrong-page contract tracking identifiers", () => {
  for (const trackingCode of [undefined,{value:"000012345678",page:1},{value:"01000000000070",page:1},{value:"0100000000007",page:2},{value:"۰۱۰۰۰۰۰۰۰۰۰۰۷",page:1}]) {
    assert.deepEqual(contractReviewRows({trackingCode})[0],{field:"trackingCode",value:"",page:null});
  }
});

test("backend status and draft parsing refuse unsupported provider or fabricated contract state", () => {
  const noApp={application:null,identityVerified:false,phoneVerified:true,canCreateDraft:true,canVerifyIdentity:false,canLookupContract:false,registrationStatus:"NoApplication",contractId:null};
  assert.deepEqual(parseContractRegistration(noApp),noApp);
  assert.equal(parseContractRegistration({...noApp,canLookupContract:true}),null);
  assert.equal(parseContractRegistration({...noApp,registrationStatus:"Confirmed"}),null);
  assert.equal(parseCustomerDraft({id:"11111111-1111-4111-8111-111111111111",status:"Confirmed",updatedAtUtc:"2027-01-01T12:00:00Z"}),null);
  assert.equal(parseCustomerDraft({id:"11111111-1111-4111-8111-111111111111",status:"Draft",updatedAtUtc:"2027-01-01T12:00:00Z"}).status,"Draft");
});

test("real registered role flow mounts reader for both roles and never submits local PDF fields", () => {
  const screen = read("../app/(shared)/contract-tracking.tsx");
  const api = read("../src/api/mobileApi.ts");
  assert.match(screen, /\["Owner", "Tenant"\] as const/);
  assert.match(screen, /\{role \? <>[\s\S]*<ContractPdfPicker key=\{readerRevision\} onRead=\{readPdf\}/);
  assert.match(screen, /contractReviewRows\(draft\)/);
  assert.match(screen, /role === "Owner"[\s\S]*قراردادهای ثبت‌شده من/);
  assert.match(screen, /role !== "Tenant" \|\| !confirmed \|\| !data\?\.canCreateDraft/);
  assert.match(screen, /await ensureMobileCustomerDraft\(apiRequest\)/);
  assert.match(screen, /expectedDraftId\.current = saved\.creditApplicationId/);
  assert.match(screen, /readerRevision !== readerVersion\.current/);
  assert.match(api, /JSON\.stringify\(\{role:"Tenant",confirm:true\}\)/);
  assert.doesNotMatch(screen, /\/preview\/|khodnevis\/reconcile|identity\/verify|paid-credit-inquiry|Linking\.openURL/);
});
