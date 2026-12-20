export function record(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
const isId = (v: unknown): v is string => typeof v === "string" &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
const isText = (v: unknown): v is string => typeof v === "string" && v.length > 0 && v.length <= 120;
const isMoney = (v: unknown): v is string => typeof v === "string" && /^\d{1,40}(\.\d{1,28})?$/.test(v);
const isInt = (v: unknown): v is number => typeof v === "number" && Number.isSafeInteger(v) && v >= 0;
const isDate = (v: unknown): v is string => typeof v === "string" && Number.isFinite(Date.parse(v));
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


const statusLabels: Record<string, string> = {
  Pending: "در انتظار", Created: "ایجادشده", Failed: "ناموفق", Unknown: "نامشخص",
  ReconciliationRequired: "در انتظار تطبیق مالی", ArrearsBlocked: "مسدود به علت معوقه",
  Succeeded: "موفق", Reversed: "برگشت‌خورده", Open: "باز", Cancelled: "لغوشده",
};
export function financialStatusLabel(value: string) {
  return Object.prototype.hasOwnProperty.call(statusLabels, value) ? statusLabels[value] : "وضعیت ثبت‌شده: " + value;
}
