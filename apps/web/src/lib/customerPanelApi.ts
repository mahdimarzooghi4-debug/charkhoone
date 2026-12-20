import { parseMonthlyProgress } from "./monthlyProgressData";
import { parseFinancialLifecycle } from "./financialLifecycleData";
import { parseCustomerSettlement } from "./customerSettlementData";
import { confirmationId, parseFinalConfirmation } from "./finalConfirmationData";
import { parseContractRegistration } from "./contractRegistrationData";
import { isContractFundingId, parseContractFundingStatus } from "./contractFundingData";
import { headers } from "next/headers";
import { parseCustomerDashboard, parseFinancialActivity, parseRegistrationState, parseApprovedFunding, parseCustomerContribution, parseSelectedLoanPlan, parseCreditVerificationStatus, parseAvailableLoanPlans, parsePublicLoanPlans, record } from "./customerPanelData";
import { parseMembershipPlans, parseMembershipPurchases } from "./membershipData";
export { faCount, faDate, toman } from "./customerPanelData";
export type { CustomerDashboard } from "./customerPanelData";

type CustomerEndpoint = "/api/v1/customer/contract-registration" | "/api/v1/customer/contract-registration/draft" | "/api/v1/mobile/bootstrap" | "/api/v1/mobile/account" |
  "/api/v1/mobile/account/activate" | "/api/v1/mobile/account/name" |
  "/api/v1/mobile/account/identity-status" | "/api/v1/credit-applications" | "/api/v1/customer/loan-plans" |
  `/api/v1/credit-applications/${string}/loan-plans` | `/api/v1/credit-applications/${string}/loan-plan` | `/api/v1/credit-applications/${string}/credit-verification/status` | `/api/v1/customer/financial-activity?page=${number}${string}` |
  `/api/v1/customer/contracts/${string}/funding-status` | `/api/v1/customer/contracts/${string}/normal-settlement-status` | `/api/v1/customer/contracts/${string}/financial-lifecycle` | `/api/v1/customer/contracts/${string}/monthly-progress` | `/api/v1/customer/contracts/${string}/final-confirmation` |
  `/api/v1/mobile/membership/plans?page=${number}` | `/api/v1/mobile/membership/purchases?page=${number}` |
  `/api/v1/mobile/membership/purchases/${string}/use`;

export async function customerApi(path: CustomerEndpoint, method = "GET", body?: unknown): Promise<Response | null> {
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true") return null;
  const token = (await headers()).get("x-forwarded-access-token")?.trim();
  if (!token || !/^[A-Za-z0-9._~-]+$/.test(token)) return null;
  try {
    const base = new URL(process.env.CHARKHOONE_API_BASE_URL ?? "");
    if (!["http:", "https:"].includes(base.protocol) || base.username || base.password ||
        base.pathname !== "/" || base.search || base.hash) return null;
    return await fetch(new URL(path, base), { method, headers: {
      authorization: `Bearer ${token}`, accept: "application/json",
      ...(body === undefined ? {} : { "content-type": "application/json" }),
    }, body: body === undefined ? undefined : JSON.stringify(body),
    cache: "no-store", redirect: "error", signal: AbortSignal.timeout(10000) });
  } catch { return null; }
}

export async function readCustomerDashboard() {
  const response = await customerApi("/api/v1/mobile/bootstrap");
  const payload: unknown = await response?.json().catch(() => null);
  return { dashboard: response?.ok ? parseCustomerDashboard(payload) : null,
    registration: response?.ok ? parseRegistrationState(payload) : null,
    approvedFunding: response?.ok ? parseApprovedFunding(payload) : null,
    contribution: response?.ok ? parseCustomerContribution(payload) : null,
    selectedPlan: response?.ok ? parseSelectedLoanPlan(payload) : null,
    unauthorized: response?.status === 401, needsActivation: response?.status === 403 &&
      record(payload) && payload.code === "local_user_not_found" };
}

export async function readFinancialActivity(page: number, contractId?: string) {
  if(contractId !== undefined && !isContractFundingId(contractId))return {activity:null,unauthorized:false};
  const response = await customerApi(`/api/v1/customer/financial-activity?page=${page}${contractId ? `&contractId=${encodeURIComponent(contractId)}` : ""}`);
  const payload: unknown = await response?.json().catch(() => null);
  return { activity: response?.ok ? parseFinancialActivity(payload, page, contractId) : null,
    unauthorized: response?.status === 401 };
}

export async function readCustomerLoanPlans(applicationId?: string) {
  if (applicationId !== undefined && !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(applicationId))
    return { plans: null, unauthorized: false };
  const response = await customerApi(applicationId === undefined ? "/api/v1/customer/loan-plans" :
    `/api/v1/credit-applications/${applicationId}/loan-plans`);
  const payload: unknown = await response?.json().catch(() => null);
  return { plans: response?.ok ? (applicationId === undefined ? parsePublicLoanPlans(payload) :
      parseAvailableLoanPlans(payload, applicationId)) : null, unauthorized: response?.status === 401 };
}

export async function readCreditVerificationStatus(applicationId: string) {
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(applicationId)) return { state: null, unauthorized: false };
  const response = await customerApi(`/api/v1/credit-applications/${applicationId}/credit-verification/status`);
  const payload: unknown = await response?.json().catch(() => null);
  return { state: response?.ok ? parseCreditVerificationStatus(payload, applicationId) : null, unauthorized: response?.status === 401 };
}

export async function readMembershipPlans(page: number) {
  const response = await customerApi(`/api/v1/mobile/membership/plans?page=${page}`);
  const payload: unknown = await response?.json().catch(() => null);
  return { data: response?.ok ? parseMembershipPlans(payload, page) : null, unauthorized: response?.status === 401 };
}
export async function readMembershipPurchases(page: number) {
  const response = await customerApi(`/api/v1/mobile/membership/purchases?page=${page}`);
  const payload: unknown = await response?.json().catch(() => null);
  return { data: response?.ok ? parseMembershipPurchases(payload, page) : null, unauthorized: response?.status === 401 };
}

export async function readContractFundingStatus(contractId: string) {
  if (!isContractFundingId(contractId)) return { state: null, unauthorized: false };
  const response = await customerApi(`/api/v1/customer/contracts/${contractId}/funding-status`);
  const payload: unknown = await response?.json().catch(() => null);
  return { state: response?.ok ? parseContractFundingStatus(payload, contractId) : null, unauthorized: response?.status === 401 };
}

export async function readCustomerContractRegistration() {
  const response = await customerApi("/api/v1/customer/contract-registration");
  return { tracking: response?.ok ? parseContractRegistration(await response.json().catch(() => null)) : null, unauthorized: response?.status === 401 };
}

export async function readFinalConfirmation(contractId: string) {
  if (!confirmationId(contractId)) return { state:null, unauthorized:false };
  const response = await customerApi(`/api/v1/customer/contracts/${contractId}/final-confirmation`);
  return {state:response?.ok ? parseFinalConfirmation(await response.json().catch(()=>null),contractId) : null, unauthorized:response?.status===401};
}

export async function readCustomerSettlement(contractId:string) {
  if(!confirmationId(contractId))return {state:null,unauthorized:false};
  const response=await customerApi(`/api/v1/customer/contracts/${contractId}/normal-settlement-status`);
  const payload:unknown=await response?.json().catch(()=>null);
  return {state:response?.ok?parseCustomerSettlement(payload,contractId):null,unauthorized:response?.status===401};
}

export async function readFinancialLifecycle(contractId:string) {
  if(!confirmationId(contractId))return {state:null,unauthorized:false};
  const response=await customerApi(`/api/v1/customer/contracts/${contractId}/financial-lifecycle`);
  const payload:unknown=await response?.json().catch(()=>null);
  return {state:response?.ok?parseFinancialLifecycle(payload,contractId):null,unauthorized:response?.status===401};
}

export async function readMonthlyProgress(contractId:string){
 if(!confirmationId(contractId))return {state:null,unauthorized:false};
 const response=await customerApi(`/api/v1/customer/contracts/${contractId}/monthly-progress`);
 const payload:unknown=await response?.json().catch(()=>null);
 return {state:response?.ok?parseMonthlyProgress(payload,contractId):null,unauthorized:response?.status===401};
}
