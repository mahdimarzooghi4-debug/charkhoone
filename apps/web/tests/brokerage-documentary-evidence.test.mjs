import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { parseDocumentaryPage } from "../src/lib/brokerageDocumentaryData.ts";
const own="11111111-1111-4111-8111-111111111111",foreign="22222222-2222-4222-8222-222222222222";
const grant={id:own,issuerBankId:own,counterpartyBankId:foreign,issuerName:"بانک",counterpartyName:"بانک دیگر",direction:"receive",maxAmountRial:"100.0000",authorizationReference:"DOC",authorizedAtUtc:"2026-01-01T10:00:00Z",revokedAtUtc:null,available:true};
const e={id:foreign,direction:"receive",issuerName:"بانک",counterpartyName:"بانک دیگر",bankReference:"REF",amountRial:"12.3456",paidAtUtc:"2026-01-01T10:00:00Z",status:"PendingReconciliation"};
test("documentary payload exact owner and pending status only",()=>{
 const value={brokerageId:own,page:1,hasMore:false,grants:[grant],items:[e]};
 assert.ok(parseDocumentaryPage(value,own,1));
 assert.equal(parseDocumentaryPage(value,foreign,1),null);
 assert.equal(parseDocumentaryPage({...value,grants:[{...grant,available:false}]},own,1),null);
 assert.equal(parseDocumentaryPage({...value,items:[{...e,status:"Succeeded"}]},own,1),null);
 assert.equal(parseDocumentaryPage({...value,items:[{...e,amountRial:"1e3"}]},own,1),null);
 assert.equal(parseDocumentaryPage({...value,items:[{...e,direction:"unknown"}]},own,1),null);
});
test("submit is bounded and exact origin, no browser token read or transfer APIs",()=>{
 const submit=readFileSync(new URL("../src/app/partner/brokerage/[id]/documentary-submit/route.ts",import.meta.url),"utf8");
 const api=readFileSync(new URL("../src/app/partner/brokerage/documentaryApi.ts",import.meta.url),"utf8");
 assert.match(submit,/request.headers.get\("origin"\)!==configured/);
 assert.match(submit,/receipt.size>2 \* 1024 \* 1024|receipt.size>2\*1024\*1024/);
 assert.match(api,/brokerageAuthorization\(ingress,development/);
 assert.match(api,/PendingReconciliation/);
 assert.doesNotMatch(api,/localStorage|\/settle|\/transfer|\/fund/);
});
