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
  amountRial: string; status: string; updatedAtUtc: string;
};
export type FinancialActivityPage = { page: number; pageSize: number; hasMore: boolean; items: FinancialActivityItem[] };
function isFinancialItem(v: unknown): v is FinancialActivityItem {
  return record(v) && isId(v.paymentInstructionId) && isId(v.contractId) && isInt(v.contractMonthNumber) &&
    ((v.role === "Tenant" && v.kind === "BankInterest") || (v.role === "Owner" && v.kind === "OwnerPayment")) &&
    isDate(v.dueAtUtc) && isMoney(v.amountRial) && isText(v.status) && isDate(v.updatedAtUtc);
}
export function parseFinancialActivity(v: unknown, expectedPage: number): FinancialActivityPage | null {
  if (!record(v) || !isInt(v.page) || v.page !== expectedPage || !isInt(v.pageSize) ||
      v.pageSize < 1 || v.pageSize > 50 || typeof v.hasMore !== "boolean" ||
      !Array.isArray(v.items) || v.items.length > v.pageSize || !v.items.every(isFinancialItem) ||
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
