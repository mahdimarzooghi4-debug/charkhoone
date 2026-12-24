import assert from "node:assert/strict";
import { parseCustomerDashboard, parseFinancialActivity, toman, faDate } from "../../apps/web/src/lib/customerPanelData.ts";
const tenantId = "11111111-1111-1111-1111-111111111111";
const ownerId = "22222222-2222-2222-2222-222222222222";
const contract = { contractId: tenantId, role: "Tenant", status: "Active", monthlyRentRial: "15000000", updatedAtUtc: "2026-03-21T00:00:00Z", terms: null };
const owner = { ...contract, contractId: ownerId, role: "Owner" };
const payment = { paymentInstructionId: "33333333-3333-3333-3333-333333333333", monthlyObligationId: "44444444-4444-4444-4444-444444444444", contractId: tenantId, contractMonthNumber: 1, kind: "Interest", dueAtUtc: "2026-03-21T00:00:00Z", amountRial: "10000001", status: "Pending" };
assert.deepEqual(parseCustomerDashboard({ contracts: [], payments: [] }), { contracts: [], payments: [] });
assert.equal(parseCustomerDashboard({ contracts: [contract, owner], payments: [payment] }).contracts.length, 2);
assert.equal(parseCustomerDashboard({ contracts: [owner], payments: [{ ...payment, contractId: ownerId }] }), null);
assert.equal(parseCustomerDashboard({ contracts: [contract], payments: [{ ...payment, amountRial: 100 }] }), null);
assert.equal(parseCustomerDashboard({ contracts: [{ ...contract, role: "Admin" }], payments: [] }), null);
assert.equal(parseCustomerDashboard({ contracts: [{ ...contract, updatedAtUtc: "invalid" }], payments: [] }), null);
assert.equal(toman("10000001"), "۱٬۰۰۰٬۰۰۰٫۱ تومان");
assert.equal(toman("90071992547409931"), "۹٬۰۰۷٬۱۹۹٬۲۵۴٬۷۴۰٬۹۹۳٫۱ تومان");
assert.equal(toman("0"), "۰ تومان");
assert.equal(toman(null), "نامشخص");
assert.match(faDate("2026-03-21T00:00:00Z"), /۱۴۰۵/);
const historyItem = { ...payment, role: "Tenant", kind: "BankInterest", updatedAtUtc: payment.dueAtUtc, status: "Succeeded", requiresReconciliation: false };
const historyPage = { page: 1, pageSize: 1, hasMore: false, items: [historyItem] };
assert.equal(parseFinancialActivity(historyPage, 1).items[0].status, "Succeeded");
assert.equal(parseFinancialActivity(historyPage, 2), null);
assert.equal(parseFinancialActivity({ ...historyPage, items: [{ ...historyItem, role: "Owner" }] }, 1), null);
assert.equal(parseFinancialActivity({ ...historyPage, items: [{ ...historyItem, role: "Owner", kind: "OwnerPayment", status: "Reversed" }] }, 1).items[0].role, "Owner");
assert.equal(parseFinancialActivity({ ...historyPage, items: [], hasMore: true }, 1), null);
assert.deepEqual(parseFinancialActivity({ ...historyPage, items: [] }, 1).items, []);
console.log("Shared customer panel data: PASS");

import { parseRegistrationState, parseCreatedDraft } from "../../apps/web/src/lib/customerPanelData.ts";
const application = { creditApplicationId: tenantId, status: "Draft", updatedAtUtc: contract.updatedAtUtc };
assert.deepEqual(parseRegistrationState({ latestCreditApplication: null }), { application: null });
assert.equal(parseRegistrationState({}), null);
assert.equal(parseRegistrationState({ latestCreditApplication: { ...application, creditApplicationId: "bad" } }), null);
assert.deepEqual(parseRegistrationState({ latestCreditApplication: application }), { application });
assert.deepEqual(parseCreatedDraft({ id: tenantId, status: "Draft", updatedAtUtc: application.updatedAtUtc }), application);
assert.equal(parseCreatedDraft({ id: tenantId, status: "IdentityPending", updatedAtUtc: application.updatedAtUtc }), null);

import { parsePublicLoanPlans, parseAvailableLoanPlans, parsePlanChoice, planChoice, matchesPlanSelection, parseSelectedLoanPlan } from "../../apps/web/src/lib/customerPanelData.ts";
const plan = { planId: ownerId, version: "v1", bankId: "bank-id", title: "طرح آزمایشی", interestTerms: "شرایط ثبت‌شده", termMonths: 12 };
assert.deepEqual(parsePublicLoanPlans([plan]), [plan]);
assert.deepEqual(parsePublicLoanPlans([]), []);
assert.equal(parsePublicLoanPlans([plan, plan]), null);
assert.equal(parsePublicLoanPlans([{ ...plan, termMonths: 24 }]), null);
assert.equal(parsePublicLoanPlans([{ ...plan, interestTerms: null }]), null);
assert.equal(parsePublicLoanPlans(Array(101).fill(plan)), null);
const available = { creditApplicationId: tenantId, applicationStatus: "PlanSelectionPending", items: [plan] };
assert.deepEqual(parseAvailableLoanPlans(available, tenantId), [plan]);
assert.equal(parseAvailableLoanPlans(available, ownerId), null);
assert.equal(parseAvailableLoanPlans({ ...available, applicationStatus: "Draft" }, tenantId), null);
assert.deepEqual(parsePlanChoice(planChoice(plan)), { planId: ownerId, version: "v1" });
assert.equal(parsePlanChoice(JSON.stringify(["../submit", "v1"])), null);
const selection = { outcome: "Selected", creditApplicationId: tenantId, applicationStatus: "PropertyContractPending",
  planId: ownerId, planVersion: "v1", updatedAtUtc: contract.updatedAtUtc };
assert.equal(matchesPlanSelection(selection, tenantId, plan), true);
assert.equal(matchesPlanSelection({ ...selection, planVersion: "v2" }, tenantId, plan), false);
assert.equal(matchesPlanSelection({ ...selection, applicationStatus: "ApprovedFunded" }, tenantId, plan), false);
assert.equal(matchesPlanSelection({ ...selection, creditApplicationId: ownerId }, tenantId, plan), false);
assert.deepEqual(parseSelectedLoanPlan({ latestCreditApplication: { selectedPlan: plan } }), plan);
console.log("Shared customer loan plan data: PASS");

import { parseCreditVerificationStatus } from "../../apps/web/src/lib/customerPanelData.ts";
const creditStatus = { applicationId: tenantId, applicationStatus: "ExternalChecksPending", providerOtpRequired: true, availability: "ProviderUnavailable", canStart: false, canVerify: false };
assert.deepEqual(parseCreditVerificationStatus(creditStatus, tenantId), { applicationStatus: "ExternalChecksPending", availability: "ProviderUnavailable" });
assert.equal(parseCreditVerificationStatus(creditStatus, ownerId), null);
assert.equal(parseCreditVerificationStatus({ ...creditStatus, canVerify: true }, tenantId), null);
assert.equal(parseCreditVerificationStatus({ ...creditStatus, availability: "Ready" }, tenantId), null);
assert.equal(parseCreditVerificationStatus(null, tenantId), null);
console.log("Shared credit verification gate: PASS");

import * as webMembership from "../../apps/web/src/lib/membershipData.ts";
import * as mobileMembership from "../../apps/mobile/src/api/membershipData.ts";
import { parseApprovedFunding } from "../../apps/web/src/lib/customerPanelData.ts";
const membershipPlan = { id: ownerId, revision: 1, name: "طرح آزمایشی", uses: 2, capRial: "90071992547409930", feeRial: "100000" };
const purchase = { id: tenantId, planId: ownerId, planRevision: 1, name: membershipPlan.name, uses: 2, capRial: membershipPlan.capRial, feeRial: membershipPlan.feeRial,
  status: "Active", capturedAtUtc: contract.updatedAtUtc, paidAtUtc: contract.updatedAtUtc, usedCount: 1, remainingUses: 1 };
for (const m of [webMembership,mobileMembership]) {
  const page = { page: 1, hasMore: false, items: [membershipPlan] };
  const purchases = { page: 1, hasMore: false, usageEnabled: true, items: [purchase] };
  assert.deepEqual(m.parseMembershipPlans(page, 1).items, [membershipPlan]);
  assert.equal(m.parseMembershipPlans(page, 2), null);
  assert.equal(m.parseMembershipPlans({ ...page, items: [membershipPlan,membershipPlan] }, 1), null);
  assert.equal(m.parseMembershipPlans({ ...page, items: [{ ...membershipPlan, feeRial: 100 }] }, 1), null);
  assert.equal(m.parseMembershipPlans({ ...page, hasMore: true }, 1), null);
  assert.deepEqual(m.parseMembershipPurchases(purchases, 1).items, [purchase]);
  assert.equal(m.parseMembershipPurchases({ ...purchases, items: [{ ...purchase, remainingUses: 2 }] }, 1), null);
  assert.equal(m.parseMembershipPurchases({ ...purchases, items: [{ ...purchase, status: "Refunded" }] }, 1), null);
  assert.equal(m.parseMembershipPurchases({ ...purchases, items: [{ ...purchase, status: "Active", paidAtUtc: null }] }, 1), null);
  assert.equal(m.canUseMembership(purchase, true, "ApprovedFunded", "90071992547409930.00"), true);
  assert.equal(m.canUseMembership(purchase, true, "ApprovedFunded", "90071992547409931"), false);
  assert.equal(m.canUseMembership(purchase, true, "ApprovedFunded", "0"), false);
  assert.equal(m.canUseMembership(purchase, true, "ApprovedFunded", null), false);
  assert.equal(m.canUseMembership(purchase, false, "ApprovedFunded", "1"), false);
  assert.equal(m.canUseMembership(purchase, true, "Draft", "1"), false);
  assert.equal(m.canUseMembership({ ...purchase, status: "Refunded", remainingUses: 0 }, true, "ApprovedFunded", "1"), false);
  assert.equal(m.parseMembershipUsage({ outcome: "Used", usageId: tenantId, remainingUses: 0 }).remainingUses, 0);
  assert.equal(m.parseMembershipUsage({ outcome: "Success", usageId: tenantId, remainingUses: 0 }), null);
}
assert.deepEqual(parseApprovedFunding({ latestCreditApplication: { creditApplicationId: tenantId, status: "ApprovedFunded", fundingAllocation: { bankApprovedLoanRial: "123" } } }), { applicationId: tenantId, approvedLoanRial: "123" });
assert.equal(parseApprovedFunding({ latestCreditApplication: { creditApplicationId: tenantId, status: "Draft", fundingAllocation: { bankApprovedLoanRial: "123" } } }), null);
console.log("Shared membership catalog, snapshots and usage gates: PASS");

import { parseFinancialActivity as parseMobileFinancialActivity } from "../../apps/mobile/src/api/financialActivityData.ts";
import { parseCustomerContribution } from "../../apps/web/src/lib/customerPanelData.ts";
for (const parse of [parseFinancialActivity, parseMobileFinancialActivity]) {
  assert.deepEqual(parse(historyPage, 1).items, [historyItem]);
  assert.equal(parse(historyPage, 2), null);
  assert.equal(parse({...historyPage, items:[{...historyItem, role:"Owner"}]},1),null);
  assert.equal(parse({...historyPage, items:[{...historyItem, role:"Owner", kind:"OwnerPayment"}]},1).items[0].role,"Owner");
  assert.equal(parse({...historyPage, items:[{...historyItem, amountRial: 100}]},1),null);
  assert.equal(parse({...historyPage, items:[{...historyItem, dueAtUtc:"invalid"}]},1),null);
  assert.equal(parse({...historyPage, items:[], hasMore:true},1),null);
}
const allocation = { contractId: ownerId, bankApprovedLoanRial: "90071992547409930", tenantContributionRial: "500000" };
const approved = { latestCreditApplication: {...application, status:"ApprovedFunded", fundingAllocation:allocation} };
assert.deepEqual(parseCustomerContribution(approved), allocation);
assert.equal(parseCustomerContribution({latestCreditApplication:{...approved.latestCreditApplication,status:"Draft"}}),null);
assert.equal(parseCustomerContribution({latestCreditApplication:{...approved.latestCreditApplication,fundingAllocation:{...allocation,tenantContributionRial:500000}}}),null);
console.log("Shared financial history and contribution requirement: PASS");

import {parseContractFundingStatus as parseWebFunding} from "../../apps/web/src/lib/contractFundingData.ts";
import {parseContractFundingStatus as parseMobileFunding} from "../../apps/mobile/src/api/contractFundingData.ts";
const evidence = { amountRial:"90071992547409930", status:"Confirmed", confirmedAtUtc:"2026-03-21T00:00:00Z" };
const arrears = {status:"Available", consecutiveMissedMonths:2, cancellationRequired:false, principalRial:"90071992547409930",lostFundReturnRial:"1",totalRial:"90071992547409931",quoteAtUtc:evidence.confirmedAtUtc};
const tenantFunding = { contractId:tenantId, role:"Tenant", contribution:evidence, ownerSettlement:null, contractStatus:"Active", arrears };
const ownerFunding = { contractId:tenantId, role:"Owner", contribution:null, ownerSettlement:evidence, contractStatus:"Cancelled", arrears:null };
for (const parse of [parseWebFunding, parseMobileFunding]) {
  assert.deepEqual(parse(tenantFunding,tenantId),tenantFunding);
  assert.deepEqual(parse(ownerFunding,tenantId),ownerFunding);
  assert.equal(parse(tenantFunding,ownerId),null);
  assert.equal(parse({...ownerFunding,arrears},tenantId),null);
  assert.equal(parse({...tenantFunding,arrears:{...arrears,totalRial:"2"}},tenantId),null);
  assert.equal(parse({...tenantFunding,arrears:{...arrears,cancellationRequired:true}},tenantId),null);
  assert.equal(parse({...tenantFunding,arrears:{...arrears,status:"CancellationRequired"}},tenantId),null);
  assert.equal(parse({...tenantFunding,ownerSettlement:evidence},tenantId),null);
  assert.equal(parse({...ownerFunding,contribution:evidence},tenantId),null);
  assert.equal(parse({...tenantFunding,contribution:{...evidence,confirmedAtUtc:null}},tenantId),null);
  assert.equal(parse({...tenantFunding,contribution:{...evidence,amountRial:"0"}},tenantId),null);
  assert.equal(parse({...tenantFunding,contribution:{...evidence,status:"Pending"}},tenantId),null);
  assert.equal(parse({...tenantFunding,contribution:{...evidence,status:"Succeeded"}},tenantId),null);
  assert.equal(parse({...tenantFunding,contribution:{...evidence,status:"NeedsReview",confirmedAtUtc:null}},tenantId).contribution.status,"NeedsReview");
  assert.equal(parse({...ownerFunding,ownerSettlement:{amountRial:"0",status:"NotRequired",confirmedAtUtc:null}},tenantId).ownerSettlement.status,"NotRequired");
}
console.log("Role-bound funding and cancellation evidence checks: PASS");

import * as webRegistration from "../../apps/web/src/lib/contractRegistrationData.ts";
import * as mobileRegistration from "../../apps/mobile/src/api/contractRegistrationData.ts";
const noRegistration = {application:null,identityVerified:false,phoneVerified:true,canCreateDraft:true,canVerifyIdentity:false,canLookupContract:false,registrationStatus:"NoApplication",contractId:null};
const confirmedRegistration = {...noRegistration,application:{...application,status:"ExternalChecksPending"},canCreateDraft:false,registrationStatus:"Confirmed",contractId:ownerId};
for (const lib of [webRegistration,mobileRegistration]) {
  assert.deepEqual(lib.parseContractRegistration(noRegistration),noRegistration);
  assert.deepEqual(lib.parseContractRegistration(confirmedRegistration),confirmedRegistration);
  assert.equal(lib.parseContractRegistration({...confirmedRegistration,contractId:null}),null);
  assert.equal(lib.parseContractRegistration({...confirmedRegistration,canCreateDraft:true}),null);
  assert.equal(lib.parseContractRegistration({...noRegistration,canLookupContract:true}),null);
  assert.equal(lib.parseContractRegistration({...noRegistration,identityVerified:true,phoneVerified:false}),null);
  assert.equal(lib.parseContractRegistration({...noRegistration,contractId:ownerId}),null);
  assert.deepEqual(lib.parseCustomerDraft({id:tenantId,status:"Draft",updatedAtUtc:application.updatedAtUtc}),application);
  assert.equal(lib.parseCustomerDraft({id:tenantId,status:"IdentityPending",updatedAtUtc:application.updatedAtUtc}),null);
}
console.log("Shared registration status and consented draft: PASS");

import * as webFinal from "../../apps/web/src/lib/finalConfirmationData.ts";
import * as mobileFinal from "../../apps/mobile/src/api/finalConfirmationData.ts";
const confirmationTerms={persianStartYear:1405,persianStartMonth:7,persianStartDay:1,termMonths:12,cashDepositRial:"100",monthlyRentRial:"0",fullDepositEquivalentRial:"100",bankApprovedLoanRial:"80",tenantContributionRial:"20",schedule:Array.from({length:12},(_,i)=>({month:i+1,dueAtUtc:new Date(Date.UTC(2026,i,1)).toISOString(),amountRial:"1"}))};
const finalReview={contractId:tenantId,role:"Tenant",contractStatus:"AwaitingCompletion",enabled:true,canConfirm:true,selfConfirmed:false,otherConfirmed:false,revision:"a".repeat(64),terms:confirmationTerms};
for(const lib of [webFinal,mobileFinal]){
  assert.deepEqual(lib.parseFinalConfirmation(finalReview,tenantId),finalReview);
  assert.equal(lib.parseFinalConfirmation(finalReview,ownerId),null);
  assert.equal(lib.parseFinalConfirmation({...finalReview,role:"Owner"},tenantId),null);
  assert.equal(lib.parseFinalConfirmation({...finalReview,enabled:false},tenantId),null);
  assert.equal(lib.parseFinalConfirmation({...finalReview,selfConfirmed:true},tenantId),null);
  assert.equal(lib.parseFinalConfirmation({...finalReview,terms:{...confirmationTerms,schedule:[]}},tenantId),null);
  assert.equal(lib.parseFinalConfirmation({...finalReview,terms:{...confirmationTerms,tenantContributionRial:"21"}},tenantId),null);
  assert.equal(lib.confirmedResult({outcome:"Confirmed",contractId:ownerId},tenantId),false);
  assert.equal(lib.confirmedResult({outcome:"AlreadyConfirmed",contractId:tenantId},tenantId),true);
}
console.log("Shared current-version final confirmation: PASS");

import * as ws from "../../apps/web/src/lib/customerSettlementData.ts";
import * as ms from "../../apps/mobile/src/api/customerSettlementData.ts";
const settlementStatus={contractId:tenantId,role:"Tenant",contractStatus:"SettlementPending",
 bankReturnStatus:"Pending",bankPrincipalRial:"700000000",tenantResidualStatus:"Unknown",
 tenantResidualRial:"200000000",completedAtUtc:null};
for(const lib of [ws,ms]){
 assert.deepEqual(lib.parseCustomerSettlement(settlementStatus,tenantId),settlementStatus);
 assert.equal(lib.parseCustomerSettlement(settlementStatus,ownerId),null);
 assert.equal(lib.parseCustomerSettlement({...settlementStatus,tenantResidualRial:200000000},tenantId),null);
 assert.equal(lib.parseCustomerSettlement({...settlementStatus,completedAtUtc:"2026-03-21T00:00:00Z"},tenantId),null);
 const ownerSettlement={...settlementStatus,role:"Owner",bankPrincipalRial:null,tenantResidualStatus:null,tenantResidualRial:null};
 assert.deepEqual(lib.parseCustomerSettlement(ownerSettlement,tenantId),ownerSettlement);
 assert.equal(lib.parseCustomerSettlement({...ownerSettlement,tenantResidualRial:"200000000"},tenantId),null);
 assert.deepEqual(lib.parseCustomerSettlement({...ownerSettlement,bankReturnStatus:"NotStarted"},tenantId).bankReturnStatus,"NotStarted");
}
console.log("Role-safe normal settlement status: PASS");

import * as wl from "../../apps/web/src/lib/financialLifecycleData.ts";
import * as ml from "../../apps/mobile/src/api/financialLifecycleData.ts";
const lifecycle={contractId:tenantId,role:"Tenant",contractStatus:"Active",recordedMonthCount:12,
 closedMonthCount:10,unclosedMonthCount:2,lastRecordedDueAtUtc:"2026-03-21T00:00:00Z",
 ownPaymentsAwaitingReconciliationCount:1,unresolvedCoverageCount:2,openLostFundReturnCount:1,
 cancellationSettlementStatus:null,cancellationCompletedAtUtc:null};
for(const lib of [wl,ml]){
 assert.deepEqual(lib.parseFinancialLifecycle(lifecycle,tenantId),lifecycle);
 assert.equal(lib.parseFinancialLifecycle(lifecycle,ownerId),null);
 assert.equal(lib.parseFinancialLifecycle({...lifecycle,closedMonthCount:11},tenantId),null);
 assert.equal(lib.parseFinancialLifecycle({...lifecycle,unresolvedCoverageCount:-1},tenantId),null);
 assert.equal(lib.parseFinancialLifecycle({...lifecycle,recordedMonthCount:0,closedMonthCount:0,unclosedMonthCount:0},tenantId),null);
 assert.equal(lib.parseFinancialLifecycle({...lifecycle,cancellationCompletedAtUtc:"2026-03-21T00:00:00Z"},tenantId),null);
 const cancelled={...lifecycle,role:"Owner",contractStatus:"Cancelled",cancellationSettlementStatus:"Completed",cancellationCompletedAtUtc:"2026-03-21T00:00:00Z"};
 assert.deepEqual(lib.parseFinancialLifecycle(cancelled,tenantId),cancelled);
 assert.equal(lib.parseFinancialLifecycle({...cancelled,cancellationCompletedAtUtc:null},tenantId),null);
}
console.log("Role-safe lifecycle and cancellation progress: PASS");

import * as wm from "../../apps/web/src/lib/monthlyProgressData.ts";
import * as mm from "../../apps/mobile/src/api/monthlyProgressData.ts";
const monthly={contractId:tenantId,role:"Tenant",contractStatus:"Active",months:[
 {month:1,dueAtUtc:"2026-03-21T00:00:00Z",obligationStatus:"Open",closedAtUtc:null,
 payments:[{paymentInstructionId:ownerId,status:"Unknown",amountRial:"90071992547409930",requiresReconciliation:true}]},
 {month:2,dueAtUtc:"2026-04-21T00:00:00Z",obligationStatus:"Covered",closedAtUtc:"2026-04-22T00:00:00Z",payments:[]}
]};
for(const lib of [wm,mm]){
 assert.deepEqual(lib.parseMonthlyProgress(monthly,tenantId),monthly);
 assert.equal(lib.parseMonthlyProgress(monthly,ownerId),null);
 assert.equal(lib.parseMonthlyProgress({...monthly,months:[monthly.months[1],monthly.months[0]]},tenantId),null);
 assert.equal(lib.parseMonthlyProgress({...monthly,months:[{...monthly.months[0],payments:[{...monthly.months[0].payments[0],requiresReconciliation:false}]}]},tenantId),null);
 assert.equal(lib.parseMonthlyProgress({...monthly,months:[{...monthly.months[0],payments:[{...monthly.months[0].payments[0],amountRial:90071992547409930}]}]},tenantId),null);
 assert.equal(lib.parseMonthlyProgress({...monthly,months:[{...monthly.months[0],payments:[{...monthly.months[0].payments[0],status:"invented"}]}]},tenantId),null);
}
console.log("Role-safe monthly contract progress: PASS");

import { parseFinancialActivity as parseMobileHistory } from "../../apps/mobile/src/api/financialActivityData.ts";
const unknownHistory = {...historyPage,items:[{...historyItem,requiresReconciliation:true}]};
for(const parse of [parseFinancialActivity,parseMobileHistory]){
 assert.equal(parse(unknownHistory,1,tenantId).items[0].requiresReconciliation,true);
 assert.equal(parse(unknownHistory,1,ownerId),null);
 assert.equal(parse({...historyPage,items:[{...historyItem,status:"Unknown",requiresReconciliation:false}]},1),null);
 assert.equal(parse({...historyPage,items:[{...historyItem,requiresReconciliation:"true"}]},1),null);
 assert.equal(parse({...historyPage,items:[{...historyItem,amountRial:90071992547409930}]},1),null);
 assert.equal(parse({...historyPage,items:[]},1,tenantId).items.length,0);
}
console.log("Contract-scoped financial history with indeterminate external evidence: PASS");
