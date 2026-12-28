export type ContractTerms = { calendar: string; persianStartYear: number; persianStartMonth: number;
  persianStartDay: number; termMonths: number; cashDepositRial: string; fullDepositEquivalentRial: string };
export type CustomerContract = { contractId: string; role: "Tenant" | "Owner"; status: string;
  monthlyRentRial: string | null; updatedAtUtc: string; terms: ContractTerms | null };
export type CustomerPayment = { paymentInstructionId: string; monthlyObligationId: string;
  contractId: string; contractMonthNumber: number; kind: string; dueAtUtc: string; amountRial: string; status: string };
export type CustomerDashboard = { contracts: CustomerContract[]; payments: CustomerPayment[] };

export function record(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
const isId = (v: unknown): v is string => typeof v === "string" &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
const isText = (v: unknown): v is string => typeof v === "string" && v.length > 0 && v.length <= 120;
const isMoney = (v: unknown): v is string => typeof v === "string" && /^\d{1,40}(\.\d{1,28})?$/.test(v);
const isInt = (v: unknown): v is number => typeof v === "number" && Number.isSafeInteger(v) && v >= 0;
const isDate = (v: unknown): v is string => typeof v === "string" && Number.isFinite(Date.parse(v));
function isTerms(v: unknown): v is ContractTerms {
  return record(v) && isText(v.calendar) && isInt(v.persianStartYear) && isInt(v.persianStartMonth) &&
    v.persianStartMonth >= 1 && v.persianStartMonth <= 12 && isInt(v.persianStartDay) &&
    v.persianStartDay >= 1 && v.persianStartDay <= 31 && isInt(v.termMonths) &&
    isMoney(v.cashDepositRial) && isMoney(v.fullDepositEquivalentRial);
}
function isContract(v: unknown): v is CustomerContract {
  return record(v) && isId(v.contractId) && (v.role === "Tenant" || v.role === "Owner") &&
    isText(v.status) && (v.monthlyRentRial === null || isMoney(v.monthlyRentRial)) &&
    isDate(v.updatedAtUtc) && (v.terms === null || isTerms(v.terms));
}
function isPayment(v: unknown): v is CustomerPayment {
  return record(v) && isId(v.paymentInstructionId) && isId(v.monthlyObligationId) && isId(v.contractId) &&
    isInt(v.contractMonthNumber) && isText(v.kind) && isDate(v.dueAtUtc) && isMoney(v.amountRial) && isText(v.status);
}
export function parseCustomerDashboard(v: unknown): CustomerDashboard | null {
  if (!record(v) || !Array.isArray(v.contracts) || !Array.isArray(v.payments) ||
      !v.contracts.every(isContract) || !v.payments.every(isPayment)) return null;
  const tenantIds = new Set(v.contracts.filter(c => c.role === "Tenant").map(c => c.contractId));
  if (!v.payments.every(p => tenantIds.has(p.contractId))) return null;
  return { contracts: v.contracts, payments: v.payments };
}
export function faCount(value: number) { return value.toLocaleString("fa-IR"); }
export function faDate(value: string) {
  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", { dateStyle: "long", timeZone: "Asia/Tehran" }).format(new Date(value));
}
// Keep the backend decimal exact: shift the decimal point to convert rial to toman.
export function toman(value: string | null) {
  if (value === null || !isMoney(value)) return "نامشخص";
  const [whole, fraction = ""] = value.split(".");
  const integer = BigInt(whole) / BigInt(10);
  const decimal = (whole.slice(-1) + fraction).replace(/0+$/, "");
  const localized = decimal.replace(/[0-9]/g, digit => Number(digit).toLocaleString("fa-IR"));
  return integer.toLocaleString("fa-IR") + (localized ? "٫" + localized : "") + " تومان";
}

export type FinancialActivityItem = {
  paymentInstructionId: string; contractId: string; contractMonthNumber: number;
  role: "Tenant" | "Owner"; kind: "BankInterest" | "OwnerPayment"; dueAtUtc: string;
  amountRial: string; status: string; updatedAtUtc: string; requiresReconciliation: boolean;
};
export type FinancialActivityPage = { page: number; pageSize: number; hasMore: boolean; items: FinancialActivityItem[] };
function isFinancialItem(v: unknown): v is FinancialActivityItem {
  return record(v) && isId(v.paymentInstructionId) && isId(v.contractId) && isInt(v.contractMonthNumber) &&
    ((v.role === "Tenant" && v.kind === "BankInterest") || (v.role === "Owner" && v.kind === "OwnerPayment")) &&
    isDate(v.dueAtUtc) && isMoney(v.amountRial) && isText(v.status) && isDate(v.updatedAtUtc) &&
    typeof v.requiresReconciliation === "boolean" &&
    (!["Unknown","ReconciliationRequired"].includes(v.status) || v.requiresReconciliation);
}
export function parseFinancialActivity(v: unknown, expectedPage: number, contractId?:string): FinancialActivityPage | null {
  if (!record(v) || !isInt(v.page) || v.page !== expectedPage || !isInt(v.pageSize) ||
      v.pageSize < 1 || v.pageSize > 50 || typeof v.hasMore !== "boolean" ||
      !Array.isArray(v.items) || v.items.length > v.pageSize || !v.items.every(isFinancialItem) ||
      (contractId !== undefined && (!isId(contractId) || !v.items.every((item:FinancialActivityItem) => item.contractId.toLowerCase()===contractId.toLowerCase()))) ||
      (v.hasMore && v.items.length !== v.pageSize)) return null;
  return { page: v.page, pageSize: v.pageSize, hasMore: v.hasMore, items: v.items };
}

export type RegistrationApplication = { creditApplicationId: string; status: string; updatedAtUtc: string };
export function parseRegistrationApplication(v: unknown): RegistrationApplication | null {
  if (!record(v) || !isId(v.creditApplicationId) || !isText(v.status) || !isDate(v.updatedAtUtc)) return null;
  return { creditApplicationId: v.creditApplicationId, status: v.status, updatedAtUtc: v.updatedAtUtc };
}
// Distinguish an explicitly empty result from an unavailable/malformed API response.
export function parseRegistrationState(v: unknown): { application: RegistrationApplication | null } | null {
  if (!record(v)) return null;
  if (v.latestCreditApplication === null) return { application: null };
  const application = parseRegistrationApplication(v.latestCreditApplication);
  return application ? { application } : null;
}
export function parseCreatedDraft(v: unknown): RegistrationApplication | null {
  if (!record(v) || v.status !== "Draft") return null;
  return parseRegistrationApplication({ creditApplicationId: v.id, status: v.status, updatedAtUtc: v.updatedAtUtc });
}

export type StructuredPublicTerms = { brokerageName: string; annualRatePercent: string; minFinanceToman: string;
  maxFinanceToman: string; totalResourcesToman: string; startsOn: string; endsOn: string; grades: string[] };
export type CustomerLoanPlan = { planId: string; version: string; bankId: string; title: string; interestTerms: string; termMonths: number; structuredPublicTerms?: StructuredPublicTerms };
const planText = (v: unknown, max: number): v is string => typeof v === "string" && v.trim().length > 0 && v.length <= max;
export function parseLoanPlan(v: unknown): CustomerLoanPlan | null {
  if (!record(v) || !isId(v.planId) || !planText(v.version, 120) || !planText(v.bankId, 256) ||
      !planText(v.title, 256) || !planText(v.interestTerms, 4000) || v.termMonths !== 12) return null;
  let structuredPublicTerms: StructuredPublicTerms | undefined;
  if (v.structuredPublicTerms !== undefined && v.structuredPublicTerms !== null) {
    const t = v.structuredPublicTerms;
    const whole = (x: unknown): x is string => typeof x === "string" && /^[0-9]{1,18}$/.test(x);
    const date = (x: unknown): x is string => typeof x === "string" && /^\d{4}-\d{2}-\d{2}$/.test(x);
    if (!record(t) || !planText(t.brokerageName, 256) || typeof t.annualRatePercent !== "string" ||
        !/^\d{1,3}(?:\.\d{1,6})?$/.test(t.annualRatePercent) || !whole(t.minFinanceToman) || !whole(t.maxFinanceToman) ||
        !whole(t.totalResourcesToman) || !date(t.startsOn) || !date(t.endsOn) || !Array.isArray(t.grades) ||
        t.grades.length < 1 || t.grades.length > 15 || !t.grades.every(g => typeof g === "string" && /^[A-E][1-3]$/.test(g))) return null;
    structuredPublicTerms = { brokerageName:t.brokerageName, annualRatePercent:t.annualRatePercent, minFinanceToman:t.minFinanceToman,
      maxFinanceToman:t.maxFinanceToman, totalResourcesToman:t.totalResourcesToman, startsOn:t.startsOn, endsOn:t.endsOn, grades:t.grades };
  }
  return { planId: v.planId, version: v.version, bankId: v.bankId, title: v.title, interestTerms: v.interestTerms, termMonths: v.termMonths,
    ...(structuredPublicTerms ? { structuredPublicTerms } : {}) };
}
export function planChoice(plan: Pick<CustomerLoanPlan, "planId" | "version">): string {
  return JSON.stringify([plan.planId, plan.version]);
}
export function parsePublicLoanPlans(v: unknown): CustomerLoanPlan[] | null {
  if (!Array.isArray(v) || v.length > 100) return null;
  const plans: CustomerLoanPlan[] = [];
  const seen = new Set<string>();
  for (const raw of v) {
    const plan = parseLoanPlan(raw);
    if (!plan) return null;
    const key = planChoice(plan);
    if (seen.has(key)) return null;
    seen.add(key); plans.push(plan);
  }
  return plans;
}
// Catalogue offers are intentionally not selectable loan-plan DTOs.
export type CatalogPublicOffer={planId:string;version:string;bankName:string;title:string;interestTerms:string;termMonths:number};
export function parseCatalogPublicOffers(v:unknown):CatalogPublicOffer[]|null {
  if(!Array.isArray(v)||v.length>100)return null;
  const rows:CatalogPublicOffer[]=[],seen=new Set<string>();
  for(const x of v){
    if(!record(x)||!isId(x.planId)||!planText(x.version,120)||!planText(x.bankName,256)||!planText(x.title,256)||!planText(x.interestTerms,10000)||!isInt(x.termMonths)||x.termMonths<1||x.termMonths>120)return null;
    const key=planChoice({planId:x.planId,version:x.version});
    if(seen.has(key))return null;seen.add(key);
    rows.push({planId:x.planId,version:x.version,bankName:x.bankName,title:x.title,interestTerms:x.interestTerms,termMonths:x.termMonths});
  }
  return rows;
}
export function parseAvailableLoanPlans(v: unknown, applicationId: string): CustomerLoanPlan[] | null {
  if (!record(v) || !isId(applicationId) || v.creditApplicationId !== applicationId ||
      v.applicationStatus !== "PlanSelectionPending") return null;
  return parsePublicLoanPlans(v.items);
}
export function parsePlanChoice(value: unknown): { planId: string; version: string } | null {
  if (typeof value !== "string" || value.length > 1024) return null;
  try {
    const v: unknown = JSON.parse(value);
    return Array.isArray(v) && v.length === 2 && isId(v[0]) && planText(v[1], 120) ?
      { planId: v[0], version: v[1] } : null;
  } catch { return null; }
}
export function matchesPlanSelection(v: unknown, applicationId: string, plan: Pick<CustomerLoanPlan, "planId" | "version">): boolean {
  return record(v) && (v.outcome === "Selected" || v.outcome === "AlreadySelected") &&
    v.creditApplicationId === applicationId && v.applicationStatus === "PropertyContractPending" &&
    v.planId === plan.planId && v.planVersion === plan.version && isDate(v.updatedAtUtc);
}
export function parseSelectedLoanPlan(v: unknown): CustomerLoanPlan | null {
  return record(v) && record(v.latestCreditApplication) ? parseLoanPlan(v.latestCreditApplication.selectedPlan) : null;
}

export function parseCreditVerificationStatus(v: unknown, applicationId: string) {
  if (!record(v) || !isId(applicationId) || v.applicationId !== applicationId ||
      !isText(v.applicationStatus) || v.providerOtpRequired !== true ||
      v.availability !== "ProviderUnavailable" || v.canStart !== false || v.canVerify !== false) return null;
  return { applicationStatus: v.applicationStatus, availability: v.availability };
}

export function parseApprovedFunding(v: unknown): { applicationId: string; approvedLoanRial: string } | null {
  if (!record(v) || !record(v.latestCreditApplication)) return null;
  const app = v.latestCreditApplication;
  if (app.status !== "ApprovedFunded" || !isId(app.creditApplicationId) || !record(app.fundingAllocation) ||
      !isMoney(app.fundingAllocation.bankApprovedLoanRial)) return null;
  return { applicationId: app.creditApplicationId, approvedLoanRial: app.fundingAllocation.bankApprovedLoanRial };
}

export function parseCustomerContribution(v: unknown): { contractId: string; bankApprovedLoanRial: string; tenantContributionRial: string } | null {
  if (!record(v) || !record(v.latestCreditApplication)) return null;
  const app = v.latestCreditApplication;
  if (app.status !== "ApprovedFunded" || !isId(app.creditApplicationId) || !record(app.fundingAllocation)) return null;
  const a = app.fundingAllocation;
  if (!isId(a.contractId) || !isMoney(a.bankApprovedLoanRial) || !isMoney(a.tenantContributionRial)) return null;
  return { contractId: a.contractId, bankApprovedLoanRial: a.bankApprovedLoanRial, tenantContributionRial: a.tenantContributionRial };
}
