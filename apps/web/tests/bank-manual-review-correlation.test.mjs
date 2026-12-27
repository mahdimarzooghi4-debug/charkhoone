import test from "node:test";
import assert from "node:assert/strict";
import {parseReviewPage,parseReviewReceipt,validBankReference,manualReviewUiReady,normalizeTomanToRial,reviewTomanDisplay} from "../src/lib/bankManualReview.ts";
const ref="CKMR-"+"a".repeat(32), id="11111111-1111-4111-8111-111111111111";
const item={approvalId:id,planTitle:"طرح آزمایشی",grade:"A1",maximumEligibleLoanRial:"100000000",revision:"b".repeat(64),
 bankReference:ref,expiresAtUtc:"2026-12-30T12:00:00Z",decisionRecorded:false,createdAtUtc:"2026-12-26T12:00:00Z"};
const wrap=(i=item)=>({page:1,pageSize:20,hasMore:false,items:[i]});
test("manual queue requires exact server reference and no fallback code",()=>{
 assert.equal(validBankReference(ref),true);assert.equal(validBankReference(id),false);
 assert.equal(parseReviewPage(wrap(),1)?.items[0].bankReference,ref);
 for(const wrong of [undefined,id,"bank-official-ref","CKMR-"+"A".repeat(32)])
  assert.equal(parseReviewPage(wrap({...item,bankReference:wrong}),1),null);
 assert.equal(parseReviewPage(wrap({...item,expiresAtUtc:"bad"}),1),null);
});
test("receipt represents exact decision only; no invented payment state",()=>{
 const r={bankReference:ref,decision:"Approved",approvedLoanRial:"90000000",decidedAtUtc:"2026-12-27T12:00:00Z"};
 assert.deepEqual(parseReviewReceipt(r),r);
 assert.equal(parseReviewReceipt({...r,decision:"Funded"}),null);
 assert.equal(parseReviewReceipt({...r,approvedLoanRial:null}),null);
 assert.equal(parseReviewReceipt({...r,decision:"Declined",approvedLoanRial:null})?.decision,"Declined");
});
test("explicit portal flags independently gate discovery",()=>{
 const oldA=process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED,oldB=process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED;
 try{
  delete process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED;process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED="true";
  assert.equal(manualReviewUiReady(),false);
  process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED="true";assert.equal(manualReviewUiReady(),true);
  delete process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED;assert.equal(manualReviewUiReady(),false);
 }finally{
  if(oldA===undefined)delete process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED;else process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED=oldA;
  if(oldB===undefined)delete process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED;else process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED=oldB;
 }
});
test("whole toman portal input is exact canonical rial, no rounding",()=>{
 assert.equal(normalizeTomanToRial("۹٬۰۰۰٬۰۰۰"),"90000000");
 assert.equal(normalizeTomanToRial("۱۲"),"120");
 assert.equal(normalizeTomanToRial("۱۲.۵"),null);
 assert.equal(normalizeTomanToRial("۱۲٬۳۴"),null);
 assert.equal(reviewTomanDisplay("123"),"۱۲ تومان و ۳ ریال");
});


import {parseBankFundingPaymentCandidate} from "../src/lib/bankManualReview.ts";
test("bank funding request is exact pending semantic state, never paid or free-form destination",()=>{
 const brokerage="22222222-2222-4222-8222-222222222222",requestId="33333333-3333-4333-8333-333333333333";
 const ready={approvalId:id,requestId:null,brokerageId:brokerage,brokerageName:"کارگزاری",amountRial:"90000000",state:"ReadyToRequest"};
 assert.deepEqual(parseBankFundingPaymentCandidate(ready,id),ready);
 const posted={...ready,requestId,state:"PaymentRequested"};
 assert.deepEqual(parseBankFundingPaymentCandidate(posted,id),posted);
 for(const wrong of [{...ready,approvalId:brokerage},{...ready,amountRial:"1.2"},{...ready,requestId},{...ready,state:"Paid"},{...posted,requestId:null},{...posted,accountId:id}])
  assert.equal(parseBankFundingPaymentCandidate(wrong,id),null);
});
