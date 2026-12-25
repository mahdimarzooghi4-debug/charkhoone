import { parseCustomerNationalId, type CustomerNationalIdProfile } from "./nationalIdData";
import { parseMonthlyProgress } from "./monthlyProgressData";
import { parseFinancialLifecycle } from "./financialLifecycleData";
import { parseCustomerSettlement } from "./customerSettlementData";
import { confirmationId, confirmationRevision, confirmedResult, parseFinalConfirmation } from "./finalConfirmationData";
import { parseContractRegistration, parseCustomerDraft } from "./contractRegistrationData";
import { isContractFundingId, parseContractFundingStatus } from "./contractFundingData";
import { parseFinancialActivity } from "./financialActivityData";
import { parseMembershipPlans, parseMembershipPurchases, parseMembershipUsage, type MembershipPlan, type MembershipPurchase, type MembershipPage } from "./membershipData";

export type MobileSelectedPlanSummary = {
  planId: string;
  version: string;
  bankId: string;
  title: string;
  interestTerms: string;
  termMonths: number;
};

export type MobileBankApprovalSummary = {
  provider: string;
  status: string;
  maximumEligibleLoanRial: string;
  approvedLoanRial: string | null;
  reasonCode: string | null;
  updatedAtUtc: string;
};

export type MobileFundingAllocationSummary = {
  contractId: string;
  bankId: string;
  fullDepositEquivalentRial: string;
  maximumEligibleLoanRial: string;
  bankApprovedLoanRial: string;
  tenantContributionRial: string;
  updatedAtUtc: string;
};

export type MobileCreditApplicationSummary = {
  creditApplicationId: string;
  status: string;
  updatedAtUtc: string;
  selectedPlan: MobileSelectedPlanSummary | null;
  bankApproval: MobileBankApprovalSummary | null;
  fundingAllocation: MobileFundingAllocationSummary | null;
};

export type MobileContractTermsSummary = {
  calendar: string;
  persianStartYear: number;
  persianStartMonth: number;
  persianStartDay: number;
  termMonths: number;
  cashDepositRial: string;
  fullDepositEquivalentRial: string;
  capturedAtUtc: string;
};

export type MobileContractSummary = {
  contractId: string;
  role: "Tenant" | "Owner";
  status: string;
  monthlyRentRial: string | null;
  updatedAtUtc: string;
  terms: MobileContractTermsSummary | null;
};

export type MobilePaymentSummary = {
  paymentInstructionId: string;
  monthlyObligationId: string;
  contractId: string;
  contractMonthNumber: number;
  kind: string;
  dueAtUtc: string;
  amountRial: string;
  status: string;
  updatedAtUtc: string;
};


export type MobileFinancingPlan = {
  planId: string;
  version: string;
  bankId: string;
  title: string;
  interestTerms: string;
  termMonths: number;
};

export type MobileFinancingPlansResponse = {
  creditApplicationId: string;
  applicationStatus: string;
  items: MobileFinancingPlan[];
};

export type MobileFinancingPlanSelectionResponse = {
  outcome: string;
  creditApplicationId: string;
  applicationStatus: string;
  planId: string;
  planVersion: string;
  bankId: string;
  title: string;
  updatedAtUtc: string;
};

export type MobileBootstrapResponse = {
  userId: string;
  latestCreditApplication: MobileCreditApplicationSummary | null;
  contracts: MobileContractSummary[];
  payments: MobilePaymentSummary[];
};

type ApiRequest = <T>(path: string, init?: RequestInit) => Promise<T>;

export type MobileAccount = { preferredName: string | null; avatarDataUrl: string | null };

export type PhoneNationalIdentityStatus = {
  verified: boolean;
  status: "Verified" | "Unverified";
  requiresVerifiedPhone: boolean;
  initiatedNewInquiry: boolean;
};

// Read-only: never starts a provider request or incurs an inquiry charge.
export const getPhoneNationalIdentityStatus = (request: ApiRequest) =>
  request<PhoneNationalIdentityStatus>("/api/v1/mobile/account/identity-status");


export const activateMobileAccount = (request: ApiRequest) => request<void>("/api/v1/mobile/account/activate", { method: "POST" });

export const getMobileAccount = (request: ApiRequest) => request<MobileAccount>("/api/v1/mobile/account");
export const getCustomerNationalId = async (request: ApiRequest): Promise<CustomerNationalIdProfile> =>
  parseCustomerNationalId(await request<unknown>("/api/v1/mobile/account/national-id"));
export const saveCustomerNationalId = async (request: ApiRequest, nationalId: string): Promise<CustomerNationalIdProfile> => {
  const result=parseCustomerNationalId(await request<unknown>("/api/v1/mobile/account/national-id", {method:"PUT",headers:{"content-type":"application/json"},body:JSON.stringify({nationalId})}));
  if(!result.saved)throw new Error("national_id_not_saved");
  return result;
};
export const updateMobileAccountName = (request: ApiRequest, preferredName: string) => request<MobileAccount>("/api/v1/mobile/account/name", {
  method: "PUT", headers: { "content-type": "application/json" }, body: JSON.stringify({ preferredName }),
});
export const updateMobileAccountPhoto = (request: ApiRequest, dataUrl: string) => request<MobileAccount>("/api/v1/mobile/account/photo", {
  method: "PUT", headers: { "content-type": "application/json" }, body: JSON.stringify({ dataUrl }),
});
export const removeMobileAccountPhoto = (request: ApiRequest) => request<MobileAccount>("/api/v1/mobile/account/photo", { method: "DELETE" });

export function getMobileBootstrap(apiRequest: ApiRequest, signal?:AbortSignal) {
  return apiRequest<MobileBootstrapResponse>("/api/v1/mobile/bootstrap", {signal});
}


export function getMobileFinancingPlans(
  apiRequest: ApiRequest,
  creditApplicationId: string,
) {
  return apiRequest<MobileFinancingPlansResponse>(
    `/api/v1/credit-applications/${encodeURIComponent(creditApplicationId)}/loan-plans`,
  );
}

export function selectMobileFinancingPlan(
  apiRequest: ApiRequest,
  creditApplicationId: string,
  plan: Pick<MobileFinancingPlan, "planId" | "version">,
) {
  return apiRequest<MobileFinancingPlanSelectionResponse>(
    `/api/v1/credit-applications/${encodeURIComponent(creditApplicationId)}/loan-plan`,
    {
      method: "POST",
      headers: {
        "content-type": "application/json",
      },
      body: JSON.stringify({
        planId: plan.planId,
        version: plan.version,
      }),
    },
  );
}

export function formatRial(value: string) {
  const [integerPart, fractionPart] = value.split(".", 2);
  const sign = integerPart.startsWith("-") ? "-" : "";
  const digits = sign ? integerPart.slice(1) : integerPart;
  const grouped = digits.replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  const exact = fractionPart === undefined
    ? `${sign}${grouped}`
    : `${sign}${grouped}.${fractionPart}`;
  return `${exact.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]).replace(/,/g, "٬").replace(/\./g, "٫")} ریال`;
}

export type MobileMembershipPlan=MembershipPlan;
export type MobileMembershipPurchase=MembershipPurchase;
export type MobileMembershipPage<T>=MembershipPage<T> & {usageEnabled?:boolean};
export async function getMobileMembershipPlans(request:ApiRequest,page:number,signal?:AbortSignal) {
  const result=parseMembershipPlans(await request<unknown>(`/api/v1/mobile/membership/plans?page=${page}`,{cache:"no-store",signal}),page);
  if(!result)throw new Error("membership_plans_invalid");
  return result;
}
export async function getMobileMembershipPurchases(request:ApiRequest,page:number,signal?:AbortSignal) {
  const result=parseMembershipPurchases(await request<unknown>(`/api/v1/mobile/membership/purchases?page=${page}`,{cache:"no-store",signal}),page);
  if(!result)throw new Error("membership_purchases_invalid");
  return result;
}
export async function useMobileMembership(request:ApiRequest,purchaseId:string,applicationId:string) {
  const result=parseMembershipUsage(await request<unknown>(`/api/v1/mobile/membership/purchases/${encodeURIComponent(purchaseId)}/use`,{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({applicationId})}));
  if(!result)throw new Error("membership_usage_unconfirmed");
  return result;
}

// Credit bureau OTP is independent of the login OTP. This is a read-only
// capability check until the actual provider protocol and billing are approved.
export async function getCreditVerificationStatus(request: ApiRequest, applicationId: string, signal?: AbortSignal) {
  const value = await request<unknown>(`/api/v1/credit-applications/${encodeURIComponent(applicationId)}/credit-verification/status`, { cache: "no-store", signal });
  if (!value || typeof value !== "object") throw new Error("credit_verification_status_invalid");
  const v = value as Record<string, unknown>;
  if (v.applicationId !== applicationId || typeof v.applicationStatus !== "string" ||
      v.providerOtpRequired !== true || v.availability !== "ProviderUnavailable" ||
      v.canStart !== false || v.canVerify !== false) throw new Error("credit_verification_status_invalid");
  return { applicationStatus: v.applicationStatus, availability: "ProviderUnavailable" as const };
}

export async function getMobileFinancialActivity(request: ApiRequest, page: number, signal?: AbortSignal, contractId?:string) {
  if(contractId !== undefined && !isContractFundingId(contractId))throw new Error("contract_id_invalid");
  const path=`/api/v1/customer/financial-activity?page=${page}${contractId?`&contractId=${encodeURIComponent(contractId)}`:""}`;
  const result = parseFinancialActivity(await request<unknown>(path, { cache: "no-store", signal }), page, contractId);
  if (!result) throw new Error("financial_activity_invalid");
  return result;
}

export async function getMobileContractFundingStatus(request: ApiRequest, contractId: string, signal?: AbortSignal) {
  if (!isContractFundingId(contractId)) throw new Error("contract_id_invalid");
  const result = parseContractFundingStatus(await request<unknown>(`/api/v1/customer/contracts/${contractId}/funding-status`, { cache: "no-store", signal }), contractId);
  if (!result) throw new Error("contract_funding_status_invalid");
  return result;
}

export async function getMobileContractRegistration(request: ApiRequest, signal?: AbortSignal) {
  const result = parseContractRegistration(await request<unknown>("/api/v1/customer/contract-registration", {cache:"no-store",signal}));
  if (!result) throw new Error("contract_registration_invalid");
  return result;
}
export async function ensureMobileCustomerDraft(request: ApiRequest) {
  const result = parseCustomerDraft(await request<unknown>("/api/v1/customer/contract-registration/draft", {
    method:"POST", headers:{"content-type":"application/json"}, body: JSON.stringify({role:"Tenant",confirm:true})
  }));
  if (!result) throw new Error("customer_draft_unconfirmed");
  return result;
}

export async function getMobileFinalConfirmation(request:ApiRequest,contractId:string,signal?:AbortSignal) {
  if(!confirmationId(contractId))throw new Error("contract_id_invalid");
  const result=parseFinalConfirmation(await request<unknown>(`/api/v1/customer/contracts/${contractId}/final-confirmation`,{cache:"no-store",signal}),contractId);
  if(!result)throw new Error("final_confirmation_invalid");
  return result;
}
export async function recordMobileFinalConfirmation(request:ApiRequest,contractId:string,revision:string) {
  if(!confirmationId(contractId)||!confirmationRevision(revision))throw new Error("final_confirmation_identity_invalid");
  const result=await request<unknown>(`/api/v1/customer/contracts/${contractId}/final-confirmation`,{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({confirm:true,revision})});
  if(!confirmedResult(result,contractId))throw new Error("final_confirmation_unconfirmed");
}

export async function getMobileCustomerSettlement(request:ApiRequest,contractId:string,signal?:AbortSignal) {
  if(!confirmationId(contractId))throw new Error("contract_id_invalid");
  const payload=await request<unknown>(`/api/v1/customer/contracts/${contractId}/normal-settlement-status`,{cache:"no-store",signal});
  const result=parseCustomerSettlement(payload,contractId);
  if(!result)throw new Error("normal_settlement_status_invalid");
  return result;
}

export async function getMobileFinancialLifecycle(request:ApiRequest,contractId:string,signal?:AbortSignal) {
  if(!confirmationId(contractId))throw new Error("contract_id_invalid");
  const payload=await request<unknown>(`/api/v1/customer/contracts/${contractId}/financial-lifecycle`,{cache:"no-store",signal});
  const result=parseFinancialLifecycle(payload,contractId);
  if(!result)throw new Error("financial_lifecycle_invalid");
  return result;
}

export async function getMobileMonthlyProgress(request:ApiRequest,contractId:string,signal?:AbortSignal){
 if(!confirmationId(contractId))throw new Error("contract_id_invalid");
 const payload=await request<unknown>(`/api/v1/customer/contracts/${contractId}/monthly-progress`,{cache:"no-store",signal});
 const result=parseMonthlyProgress(payload,contractId);
 if(!result)throw new Error("monthly_progress_invalid");
 return result;
}

import { completeSummary, intakeId, parseIntake, parseIntakeBankSummary, sameSummary,type ConfirmedIntake } from "./customerIntakeData";
import type { ContractDraft } from "../pdf/contractPdfTypes";
const intakePath="/api/v1/customer/contract-intake";
export async function readMobileIntake(request:ApiRequest,signal?:AbortSignal){return parseIntake(await request<unknown>(intakePath,{cache:"no-store",signal}));}
export async function saveMobileIntake(request:ApiRequest,summary:ContractDraft){
 if(!completeSummary(summary))throw Error("summary_incomplete");
 const result=parseIntake(await request<unknown>(intakePath,{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({role:"Tenant",confirm:true,fields:summary})}));
 if(!result||result.status!=="Draft"||!sameSummary(summary,result.summary))throw Error("summary_unconfirmed");return result;
}
export async function advanceMobileIntake(request:ApiRequest,intake:ConfirmedIntake,confirmIdentity:boolean){
 if(!intakeId(intake.applicationId)||!intakeId(intake.revision))throw Error("intake_invalid");
 const value=await request<{applicationId?:unknown;status?:unknown}>(`${intakePath}/${intake.applicationId}/next`,{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({revision:intake.revision,confirmIdentity})});
 if(value.applicationId!==intake.applicationId||value.status!=="IdentityPending")throw Error("submission_unconfirmed");return value;
}
export async function getIntakeBankSummary(request:ApiRequest,id:string,signal?:AbortSignal){
 if(!intakeId(id))throw Error("intake_invalid");return parseIntakeBankSummary(await request<unknown>(`${intakePath}/${id}/bank-summary`,{cache:"no-store",signal}),id);
}
export async function confirmIntakeBank(request:ApiRequest,id:string,revision:string){
 if(!intakeId(id)||! /^[a-f0-9]{64}$/.test(revision))throw Error("bank_summary_invalid");
 const response=await request<{applicationId?:unknown;status?:unknown;outcome?:unknown}>(`${intakePath}/${id}/bank-confirm`,{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({revision,confirm:true})});
 if(response.applicationId!==id||typeof response.status!=="string"||!["BankApprovalPending","ExternalCheckIndeterminate","FundingPending","ApprovedFunded","Rejected"].includes(response.status))throw Error("bank_submission_unconfirmed");
 return response;
}

export async function prepareMobileMembership(request:ApiRequest,applicationId:string,plan:MembershipPlan){
 if(!intakeId(applicationId)||!intakeId(plan.id)||!Number.isInteger(plan.revision)||plan.revision<1)throw Error("membership_selection_invalid");
 const r=await request<{purchaseId?:unknown;planId?:unknown;revision?:unknown;feeRial?:unknown;paymentAvailable?:unknown}>("/api/v1/mobile/membership/purchases/prepare",{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({applicationId,planId:plan.id,revision:plan.revision,confirm:true})});
 if(!intakeId(r.purchaseId)||r.planId!==plan.id||r.revision!==plan.revision||r.paymentAvailable!==false||typeof r.feeRial!=="string"||BigInt(r.feeRial)!==BigInt(plan.feeRial.split(".")[0]))throw Error("membership_selection_unconfirmed");
 return r;
}
