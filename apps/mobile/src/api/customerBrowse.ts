// Reuse the web's strict, dependency-free DTO parsers. No local catalogue,
// estimated bank terms, addresses or ownership assertions.
import { parsePublicLoanPlans, parseAvailableLoanPlans, parseLoanPlan, parseRegistrationState, type CustomerLoanPlan } from "../../../web/src/lib/customerPanelData.ts";
import { parseCustomerProperties, type CustomerPropertyPage } from "../../../web/src/lib/customerPropertyData.ts";
import type { MobileContractSummary } from "./mobileApi";

type Request = <T>(path: string, init?: RequestInit) => Promise<T>;
export type PlanMode = { kind: "browse" } | { kind: "select"; applicationId: string } | { kind: "selected"; plan: CustomerLoanPlan };

export function planMode(bootstrap: unknown): PlanMode {
  const state = parseRegistrationState(bootstrap);
  if (!state) throw Error("mobile_plan_application_invalid");
  if (!state.application) return { kind: "browse" };
  const raw = (bootstrap as { latestCreditApplication: { selectedPlan?: unknown } }).latestCreditApplication.selectedPlan;
  if (raw !== null) {
    const plan = parseLoanPlan(raw);
    if (!plan) throw Error("mobile_selected_plan_invalid");
    return { kind: "selected", plan };
  }
  return state.application.status === "PlanSelectionPending"
    ? { kind: "select", applicationId: state.application.creditApplicationId }
    : { kind: "browse" };
}

export async function getCustomerPublicPlans(request: Request, signal?: AbortSignal) {
  const rows = parsePublicLoanPlans(await request<unknown>("/api/v1/customer/loan-plans", { cache: "no-store", signal }));
  if (!rows) throw Error("mobile_public_plans_invalid");
  return rows;
}

export function exactAvailablePlans(value: unknown, applicationId: string) {
  const rows = parseAvailableLoanPlans(value, applicationId);
  if (!rows) throw Error("mobile_available_plans_invalid");
  return rows;
}

export async function getCustomerProperties(request: Request, page: number, signal?: AbortSignal): Promise<CustomerPropertyPage> {
  if (!Number.isSafeInteger(page) || page < 1 || page > 10000) throw Error("mobile_properties_page_invalid");
  const result = parseCustomerProperties(await request<unknown>(`/api/v1/customer/properties?page=${page}`, { cache: "no-store", signal }), page);
  if (!result) throw Error("mobile_properties_response_invalid");
  return result;
}
export type ContractRoleFilter = "all" | "Tenant" | "Owner";
export type ContractStatusFilter = "all" | "Active" | "Other";
export function filterCustomerContracts(items: MobileContractSummary[], role: ContractRoleFilter, state: ContractStatusFilter) {
  return items.filter(c => (role === "all" || c.role === role) &&
    (state === "all" || (state === "Active" ? c.status === "Active" : c.status !== "Active")));
}
export function selectCustomerContract(items: MobileContractSummary[], contractId: unknown, role: "Tenant" | "Owner") {
  // Arrays, empty strings and malformed identifiers never select another row.
  if (typeof contractId !== "string" || !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(contractId)) return null;
  return items.find(c => c.role === role && c.contractId === contractId) ?? null;
}
