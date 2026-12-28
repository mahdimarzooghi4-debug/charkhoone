import test from "node:test";
import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {parseBoundContribution,parseBoundContributionForm,parseBoundMembershipReadiness,matchingBoundContribution,adminBoundContributionAllowed,boundContributionStatus} from "../src/lib/boundContributionData.ts";
const contractId="11111111-1111-4111-8111-111111111111",allocationId="22222222-2222-4222-8222-222222222222",brokerageId="33333333-3333-4333-8333-333333333333",applicationId="44444444-4444-4444-8444-444444444444",requestId="55555555-5555-4555-8555-555555555555";
const ready={contractId,allocationId,brokerageId,amountRial:"101",requestId:null,state:"ReadyToRequest"};
test("exact allocation/contract, only verified receipt status confirms payment",()=>{
 assert.deepEqual(parseBoundContribution(ready,contractId,allocationId),ready);
 for(const bad of [{...ready,state:"PaymentConfirmed"},{...ready,requestId},{...ready,amountRial:"0"},{...ready,amountRial:101},{...ready,amountRial:"1.01"},{...ready,account:"fake"},{...ready,contractId:applicationId},{...ready,allocationId:applicationId}])assert.equal(parseBoundContribution(bad,contractId,allocationId),null);
 const pending={...ready,requestId,state:"PaymentRequested"},confirmed={...pending,state:"PaymentConfirmed"};
 assert.ok(parseBoundContribution(pending,contractId,allocationId));assert.ok(parseBoundContribution(confirmed,contractId,allocationId));
 assert.match(boundContributionStatus(pending.state),/در انتظار پرداخت/);assert.equal(boundContributionStatus(confirmed.state),"پرداخت تأییدشده");
 assert.equal(matchingBoundContribution(ready,pending),true);assert.equal(matchingBoundContribution(ready,{...pending,amountRial:"102"}),false);
});
const form=(obj)=>{const f=new FormData();for(const [k,v] of Object.entries(obj))f.append(k,v);return f;};
test("scope-only form; exact API path; no manual amount or account",()=>{
 const admin={contractId,allocationId,confirm:"yes"},tenant={...admin,applicationId};
 assert.deepEqual(parseBoundContributionForm(form(admin),false),{applicationId:null,contractId,allocationId});
 assert.deepEqual(parseBoundContributionForm(form(tenant),true),{applicationId,contractId,allocationId});
 for(const bad of [{...tenant,amountRial:"1"},{...tenant,destination:"x"},{...tenant,confirm:"no"},{...tenant,allocationId:"../x"}])assert.equal(parseBoundContributionForm(form(bad),true),null);
 assert.equal(parseBoundContributionForm(form(tenant),false),null);
 const repeat=form(tenant);repeat.append("applicationId",contractId);assert.equal(parseBoundContributionForm(repeat,true),null);
 const u=new URL("https://example.test/api/v1/admin/funding-allocations/"+allocationId+"/initial-brokerage-placement"),old=process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED;
 try{delete process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED;assert.equal(adminBoundContributionAllowed(u,{}),false);
 process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED="true";assert.equal(adminBoundContributionAllowed(u,{}),true);assert.equal(adminBoundContributionAllowed(u,{method:"POST"}),true);
 assert.equal(adminBoundContributionAllowed(u,{method:"POST",body:"{}"}),false);assert.equal(adminBoundContributionAllowed(u,{method:"PUT"}),false);
 assert.equal(adminBoundContributionAllowed(new URL(u+"?amount=10"),{method:"POST"}),false);
 }finally{if(old===undefined)delete process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED;else process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED=old;}
});
test("bound membership readiness is explicit and exact, never inferred from FundingPending alone",()=>{
 const eligible={applicationId,allocationId,approvedLoanRial:"100",tenantContributionRial:"101"};
 assert.deepEqual(parseBoundMembershipReadiness(eligible,applicationId),eligible);
 assert.equal(parseBoundMembershipReadiness(eligible,contractId),null);assert.equal(parseBoundMembershipReadiness({...eligible,approvedLoanRial:"0"},applicationId),null);
 assert.equal(parseBoundMembershipReadiness({...eligible,tenantContributionRial:"1.01"},applicationId),null);
 const source=readFileSync(new URL("../src/app/customer-panel/[section]/actions.ts",import.meta.url),"utf8");
 assert.match(source,/readBoundMembershipReadiness\(applicationId\)/);
 assert.match(source,/if\(!await readBoundMembershipReadiness\(applicationId\)\)/);
});
test("no-body requests re-read exact scopes before and after submission and verify origin",()=>{
 const read=p=>readFileSync(new URL(p,import.meta.url),"utf8"),api=read("../src/lib/boundContributionApi.ts");
 assert.match(api,/bootstrap\.dashboard\?\.contracts\.some\(c=>c.role==="Tenant"/);
 assert.match(api,/same\(item.fundingAllocation\?\.id,allocationId\)/);
 assert.match(api,/reread.requestId===submitted.requestId/);
 assert.doesNotMatch(api,/body:|window\.location|localStorage/);
 for(const p of ["../src/app/user/receive-pay/bound-contribution-request/route.ts","../src/app/admin/cases/[id]/bound-placement-request/route.ts"]){
  const route=read(p);assert.match(route,/request.headers.get\("origin"\)!==origin/);assert.match(route,/length>4096/);assert.match(route,/parseBoundContributionForm/);
 }
});
