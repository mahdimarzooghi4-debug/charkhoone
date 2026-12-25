import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { contractReviewRows } from "../src/pdf/contractReviewData.ts";
import { acceptContractPdfMessage } from "../src/pdf/contractPdfTypes.ts";
import { completeSummary,parseIntake,sameSummary,parseIntakeBankSummary } from "../src/api/customerIntakeData.ts";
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

test("customer intake requires confirmed complete local summary and exact server receipt",()=>{
 const screen=read("../app/(shared)/contract-tracking.tsx"),api=read("../src/api/mobileApi.ts");
 assert.match(screen,/\["Owner", "Tenant"\] as const/);
 assert.match(screen,/<ContractPdfPicker key=\{readerRevision\} onRead=\{readPdf\}/);
 assert.match(screen,/contractReviewRows\(draft\)/);
 assert.match(screen,/!confirmed\|\|!completeSummary\(draft\)/);
 assert.match(screen,/await saveMobileIntake\(apiRequest,draft\)/);
 assert.match(screen,/await advanceMobileIntake\(apiRequest,saved,identityConsent\)/);
 assert.match(api,/sameSummary\(summary,result.summary\)/);
 assert.match(api,/revision:intake.revision,confirmIdentity/);
 assert.doesNotMatch(screen,/\/preview\/|Linking\.openURL/);
});

test("intake parser rejects missing data and forged bank amount",()=>{
 const summary=Object.fromEntries(["trackingCode","owner","tenant","start","end","depositRial","rentRial"].map(f=>[f,{value:f==="trackingCode"?"0000123456789":f.endsWith("Rial")?"0":"sample",page:1}]));
 assert.ok(completeSummary(summary));assert.equal(completeSummary({...summary,trackingCode:{value:"123",page:1}}),false);
 const id="11111111-1111-4111-8111-111111111111",rev="22222222-2222-4222-8222-222222222222";
 const value={intake:{applicationId:id,revision:rev,status:"Draft",summary,bankConsentRecorded:false}};
 assert.ok(sameSummary(parseIntake(value).summary,summary));assert.throws(()=>parseIntake({...value,intake:{...value.intake,summary:{}}}));
 const bank={applicationId:id,revision:"a".repeat(64),grade:"C3",planTitle:"sample",interestTerms:"sample",termMonths:12,maximumEligibleLoanRial:"40",fullDepositRial:"100",estimatedContributionRial:"60",canSend:false,consentRecorded:false};
 assert.equal(parseIntakeBankSummary(bank,id).canSend,false);assert.throws(()=>parseIntakeBankSummary({...bank,estimatedContributionRial:"61"},id));
});
