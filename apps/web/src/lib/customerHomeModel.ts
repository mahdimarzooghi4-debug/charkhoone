import type { CustomerDashboard, FinancialActivityPage, RegistrationApplication } from "./customerPanelData";
import type { MembershipPurchasesPage } from "./membershipData";

const openPaymentStates = new Set(["Created","Pending","Unknown","ReconciliationRequired","ArrearsBlocked"]);
const applicationTerminal = new Set(["ApprovedFunded","Rejected","Withdrawn","Expired"]);
export function customerHomeSummary(dashboard: CustomerDashboard, financial: FinancialActivityPage | null,
  membership: MembershipPurchasesPage | null, application: RegistrationApplication | null) {
  const active = dashboard.contracts.filter(c=>c.status==="Active");
  const pending = financial?.items.filter(x=>openPaymentStates.has(x.status)||x.requiresReconciliation) ?? null;
  const tenantPending=pending?.filter(x=>x.role==="Tenant"&&x.kind==="BankInterest")??null;
  const ownerPending=pending?.filter(x=>x.role==="Owner"&&x.kind==="OwnerPayment")??null;
  const activeMemberships=membership?.items.filter(x=>x.status==="Active")??null;
  return {activeContracts:active.length,activeTenant:active.filter(c=>c.role==="Tenant").length,
    activeOwner:active.filter(c=>c.role==="Owner").length,tenantPending,ownerPending,
    activeMemberships,openApplication:application!==null&&!applicationTerminal.has(application.status)};
}
