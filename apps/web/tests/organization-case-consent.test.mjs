import test from "node:test";
import assert from "node:assert/strict";
import {parseCustomerCaseConsent,parseOrganizationCases,organizationCaseStateLabel,shareLabel} from "../src/lib/organizationCaseConsentData.ts";
const app="11111111-1111-4111-8111-111111111111",org="22222222-2222-4222-8222-222222222222",plan="33333333-3333-4333-8333-333333333333",acceptance="44444444-4444-4444-8444-444444444444",id="55555555-5555-4555-8555-555555555555";
const base={title:"طرح",version:"v1",bankName:"بانک",organizationShareBps:2500,tenantShareBps:7500};
const choice={...base,acceptanceId:acceptance,organizationId:org,planVersionId:plan,organizationName:"سازمان",interestTerms:"شرایط",termMonths:12,
 details:{annualRatePercent:"23",minFinanceToman:"1000000",maxFinanceToman:"500000000",totalResourcesToman:"1000000000",startsOn:"2026-12-01",endsOn:"2027-12-31",grades:["A1","C3"]}};
const current={...base,id,acceptanceId:acceptance,organizationId:org,planVersionId:plan,organizationName:"سازمان",consentedAtUtc:"2026-12-27T00:00:00Z",caseState:"AwaitingStructuredProcessing",contractStatus:null,canWithdraw:true};
test("customer accepted organization plan consent shows exact payer split without fabricated activation",()=>{
 assert.deepEqual(parseCustomerCaseConsent({applicationId:app,current:null,choices:[choice]},app).choices,[choice]);
 assert.equal(parseCustomerCaseConsent({applicationId:app,current:null,choices:[{...choice,tenantShareBps:10000}]},app),null);
 assert.deepEqual(parseCustomerCaseConsent({applicationId:app,current,choices:[]},app).current,current);
 assert.equal(parseCustomerCaseConsent({applicationId:app,current,choices:[choice]},app),null);
 assert.equal(parseCustomerCaseConsent({applicationId:org,current,choices:[]},app),null);
 assert.match(organizationCaseStateLabel("AwaitingStructuredProcessing"),/در انتظار/);
 assert.equal(shareLabel(2500),"۲۵٪");
});
test("organization cases parse only exact scope and no raw identifiers, no unbound contract status",()=>{
 const row={...base,id,firstName:"مریم",lastName:"احمدی",consentedAtUtc:"2026-12-27T00:00:00Z",caseState:"AwaitingStructuredProcessing",contractStatus:null};
 const view={organizationId:org,page:1,pageSize:25,hasMore:false,items:[row]};
 assert.deepEqual(parseOrganizationCases(view,org,1).items,[row]);
 assert.equal(parseOrganizationCases({...view,organizationId:app},org,1),null);
 assert.equal(parseOrganizationCases({...view,items:[{...row,applicantUserId:app}]},org,1),null);
 assert.equal(parseOrganizationCases({...view,items:[{...row,contractStatus:"Active"}]},org,1),null);
 assert.equal(parseOrganizationCases({...view,pageSize:10000,hasMore:true},org,1,true),null);
});
