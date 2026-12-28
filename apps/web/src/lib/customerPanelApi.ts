import {parseCustomerCaseConsent,parseOrganizationPlanOffers,caseId} from "./organizationCaseConsentData";
import {parseIntake,parseIntakeBankSummary,intakeId} from "./customerIntakeData";
import { parseMonthlyProgress } from "./monthlyProgressData";
import { parseFinancialLifecycle } from "./financialLifecycleData";
import { parseCustomerSettlement } from "./customerSettlementData";
import { confirmationId, parseFinalConfirmation } from "./finalConfirmationData";
import { parseContractRegistration } from "./contractRegistrationData";
import { isContractFundingId, parseContractFundingStatus } from "./contractFundingData";
import { headers } from "next/headers";
import { parseCustomerProperties } from "./customerPropertyData";
import { requestCustomerApi, bootstrapState, bootstrapDiagnostic } from "./customerBootstrapPolicy";
import { parseCustomerDashboard, parseFinancialActivity, parseRegistrationState, parseApprovedFunding, parseCustomerContribution, parseSelectedLoanPlan, parseCreditVerificationStatus, parseAvailableLoanPlans, parsePublicLoanPlans, parseCatalogPublicOffers, record } from "./customerPanelData";
import { parseMembershipPlans, parseMembershipPurchases } from "./membershipData";
export { faCount, faDate, toman } from "./customerPanelData";
export type { CustomerDashboard } from "./customerPanelData";

type CustomerEndpoint = `/api/v1/credit-applications/${string}/bound-membership-readiness` | `/api/v1/credit-applications/${string}/tenant-contribution-payment-request` | "/api/v1/mobile/membership/purchases/prepare" | "/api/v1/customer/contract-intake" | `/api/v1/customer/contract-intake/${string}/next` | `/api/v1/customer/contract-intake/${string}/bank-summary` | `/api/v1/customer/contract-intake/${string}/bank-confirm` | `/api/v1/customer/properties?page=${number}` | "/api/v1/customer/contract-registration" | "/api/v1/customer/contract-registration/draft" | "/api/v1/mobile/bootstrap" | "/api/v1/mobile/account" |
  "/api/v1/mobile/account/activate" | "/api/v1/mobile/account/name" | "/api/v1/mobile/account/photo" | "/api/v1/mobile/account/national-id" |
  "/api/v1/mobile/account/organization-links" | "/api/v1/mobile/account/organization-links/preview" | "/api/v1/mobile/account/organization-links/consent" | `/api/v1/mobile/account/organization-links/${string}/revoke` | "/api/v1/mobile/account/identity-status" | "/api/v1/credit-applications" | "/api/v1/customer/loan-plans" | "/api/v1/customer/public-plan-offers" | "/api/v1/customer/organization-plan-offers" |
  `/api/v1/credit-applications/${string}/organization-plan-consent` | `/api/v1/credit-applications/${string}/organization-plan-consent/${string}/withdraw` | `/api/v1/credit-applications/${string}/organization-plan-consent/${string}/bind` | `/api/v1/credit-applications/${string}/loan-plans` | `/api/v1/credit-applications/${string}/loan-plans?includeStructuredPublic=true` | `/api/v1/credit-applications/${string}/loan-plan` | `/api/v1/credit-applications/${string}/credit-verification/status` | `/api/v1/customer/financial-activity?page=${number}${string}` |
  `/api/v1/customer/contracts/${string}/funding-status` | `/api/v1/customer/contracts/${string}/normal-settlement-status` | `/api/v1/customer/contracts/${string}/financial-lifecycle` | `/api/v1/customer/contracts/${string}/monthly-progress` | `/api/v1/customer/contracts/${string}/final-confirmation` |
  `/api/v1/mobile/membership/plans?page=${number}` | `/api/v1/mobile/membership/purchases?page=${number}` |
  `/api/v1/mobile/membership/purchases/${string}/use` | `/api/v1/contracts/${string}/structured-collections` | `/api/v1/contracts/${string}/structured-collections/${number}/request`;

async function customerApiOutcome(path: CustomerEndpoint, method = "GET", body?: unknown) {
  const enabled = process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED === "true";
  return requestCustomerApi({ enabled,
    forwardedToken: enabled ? (await headers()).get("x-forwarded-access-token") : null,
    baseUrl: process.env.CHARKHOONE_API_BASE_URL ?? "", path, method, body });
}

export async function customerApi(path: CustomerEndpoint, method = "GET", body?: unknown): Promise<Response | null> {
  const outcome = await customerApiOutcome(path, method, body);
  return outcome.kind === "http" ? outcome.response : null;
}

export async function readCustomerDashboard() {
  const outcome = await customerApiOutcome("/api/v1/mobile/bootstrap");
  const response = outcome.kind === "http" ? outcome.response : null;
  const payload: unknown = await response?.json().catch(() => null);
  const dashboard = response?.ok ? parseCustomerDashboard(payload) : null;
  const state = bootstrapState(outcome, payload, dashboard !== null);
  // Scoped and safe for production logs even when authentication fails.
  // Never print header contents, claims, account IDs, response body or cookies.
  console.info("[customer-auth]", JSON.stringify(bootstrapDiagnostic(outcome, state)));
  return { dashboard,
    registration: response?.ok ? parseRegistrationState(payload) : null,
    approvedFunding: response?.ok ? parseApprovedFunding(payload) : null,
    contribution: response?.ok ? parseCustomerContribution(payload) : null,
    selectedPlan: response?.ok ? parseSelectedLoanPlan(payload) : null,
    state, unauthorized: state === "unauthorized", needsActivation: state === "activation_required" };
}

export async function readCustomerProperties(page: number) {
  const response = await customerApi(`/api/v1/customer/properties?page=${page}`);
  const payload: unknown = await response?.json().catch(() => null);
  return { data: response?.ok ? parseCustomerProperties(payload,page) : null, unauthorized: response?.status === 401 };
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
    process.env.CHARKHOONE_STRUCTURED_PUBLIC_SELECTION_WEB_ENABLED === "true"
      ? `/api/v1/credit-applications/${applicationId}/loan-plans?includeStructuredPublic=true`
      : `/api/v1/credit-applications/${applicationId}/loan-plans`);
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

export async function readCustomerIntake(){
 const response=await customerApi("/api/v1/customer/contract-intake");
 try{return {intake:response?.ok?parseIntake(await response.json()):null,available:!!response?.ok,unauthorized:response?.status===401};}catch{return {intake:null,available:false,unauthorized:false};}
}
export async function readIntakeBankSummary(id:string){
 if(!intakeId(id))return null;
 const response=await customerApi(`/api/v1/customer/contract-intake/${id}/bank-summary`);
 try{return response?.ok?parseIntakeBankSummary(await response.json(),id):null;}catch{return null;}
}

export async function readCustomerCaseConsent(applicationId:string){
 if(!caseId(applicationId))return null;
 const response=await customerApi(`/api/v1/credit-applications/${applicationId}/organization-plan-consent`);
 return response?.ok?parseCustomerCaseConsent(await response.json().catch(()=>null),applicationId):null;
}

export async function readCustomerPublicOffers(){
  const response=await customerApi("/api/v1/customer/public-plan-offers");
  return response?.ok?parseCatalogPublicOffers(await response.json().catch(()=>null)):null;
}

export async function readCustomerOrganizationOffers(){
 const response=await customerApi("/api/v1/customer/organization-plan-offers");
 return response?.ok?parseOrganizationPlanOffers(await response.json().catch(()=>null)):null;
}
