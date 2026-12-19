import { headers } from "next/headers";

type CustomerEndpoint = "/api/v1/mobile/bootstrap" | "/api/v1/mobile/account" |
  "/api/v1/mobile/account/activate" | "/api/v1/mobile/account/name" |
  "/api/v1/mobile/account/identity-status";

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

export type ContractTerms = { calendar: string; persianStartYear: number; persianStartMonth: number;
  persianStartDay: number; termMonths: number; cashDepositRial: string; fullDepositEquivalentRial: string };
export type CustomerContract = { contractId: string; role: "Tenant" | "Owner"; status: string;
  monthlyRentRial: string | null; updatedAtUtc: string; terms: ContractTerms | null };
export type CustomerPayment = { paymentInstructionId: string; monthlyObligationId: string;
  contractId: string; contractMonthNumber: number; kind: string; dueAtUtc: string; amountRial: string; status: string };
export type CustomerDashboard = { contracts: CustomerContract[]; payments: CustomerPayment[] };

function record(value: unknown): value is Record<string, unknown> {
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
export async function readCustomerDashboard() {
  const response = await customerApi("/api/v1/mobile/bootstrap");
  const payload: unknown = await response?.json().catch(() => null);
  return { dashboard: response?.ok ? parseCustomerDashboard(payload) : null,
    unauthorized: response?.status === 401, needsActivation: response?.status === 403 &&
      record(payload) && payload.code === "local_user_not_found" };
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
