
export type FundingEvidence = { amountRial: string; status: string; confirmedAtUtc: string | null };
export type ArrearsStatus = {
  status: string; consecutiveMissedMonths: number | null; cancellationRequired: boolean | null;
  principalRial: string | null; lostFundReturnRial: string | null; totalRial: string | null; quoteAtUtc: string | null;
};
export type ContractFundingStatus = {
  contractId: string; role: "Tenant" | "Owner";
  contribution: FundingEvidence | null; ownerSettlement: FundingEvidence | null;
  contractStatus: string; arrears: ArrearsStatus | null;
};
const statuses = new Set(["NotRequired", "NotStarted", "Pending", "Unknown", "Failed", "NeedsReview", "Confirmed"]);
const isObject = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
export const isContractFundingId = (v: unknown): v is string => typeof v === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
function isEvidence(v: unknown): v is FundingEvidence {
  if (!isObject(v) || typeof v.amountRial !== "string" || !/^\d{1,40}(\.\d{1,28})?$/.test(v.amountRial) ||
      typeof v.status !== "string" || !statuses.has(v.status)) return false;
  const zero = /^0+(\.0+)?$/.test(v.amountRial);
  if (v.status === "Confirmed") return !zero && typeof v.confirmedAtUtc === "string" && Number.isFinite(Date.parse(v.confirmedAtUtc));
  return v.confirmedAtUtc === null && (v.status !== "NotRequired" || zero);
}

const contractStates = new Set(["Draft","AwaitingFunding","AwaitingCompletion","Active","SettlementPending","Settled","CancellationPending","Cancelled"]);
const arrearsStates = new Set(["Unavailable","CancellationRequired","NotActive","AwaitingReconciliation","NoArrears","Available"]);
const isWholeMoney = (v: unknown): v is string => typeof v === "string" && /^\d{1,40}$/.test(v);
function isArrears(v: unknown): v is ArrearsStatus {
  if (!isObject(v) || typeof v.status !== "string" || !arrearsStates.has(v.status)) return false;
  if (v.consecutiveMissedMonths !== null && (typeof v.consecutiveMissedMonths !== "number" ||
      !Number.isSafeInteger(v.consecutiveMissedMonths) || v.consecutiveMissedMonths < 0)) return false;
  if (v.cancellationRequired !== null && typeof v.cancellationRequired !== "boolean") return false;
  if ((v.consecutiveMissedMonths === null) !== (v.cancellationRequired === null)) return false;
  if (v.cancellationRequired === true && v.status !== "CancellationRequired") return false;
  if (v.status === "Available") return isWholeMoney(v.principalRial) && isWholeMoney(v.lostFundReturnRial) &&
      isWholeMoney(v.totalRial) && BigInt(v.principalRial) > BigInt(0) &&
      BigInt(v.principalRial) + BigInt(v.lostFundReturnRial) === BigInt(v.totalRial) &&
      typeof v.quoteAtUtc === "string" && Number.isFinite(Date.parse(v.quoteAtUtc));
  return v.principalRial === null && v.lostFundReturnRial === null && v.totalRial === null && v.quoteAtUtc === null;
}
export function arrearsStatusLabel(status: string) {
  switch(status) {
    case "Available": return "معوقه قابل محاسبه";
    case "NoArrears": return "معوقه پوشش‌داده‌شده قابل بازپرداخت ثبت نشده است";
    case "AwaitingReconciliation": return "تراکنش قبلی در انتظار تطبیق مالی";
    case "CancellationRequired": return "فرایند فسخ؛ بازپرداخت عادی معوقه بسته است";
    case "NotActive": return "قرارداد فعال نیست";
    default: return "محاسبه معوقه در دسترس نیست";
  }
}
export function contractLifecycleLabel(status: string) {
  switch(status) {
    case "Draft": return "پیش‌نویس";
    case "AwaitingFunding": return "در انتظار تأمین مالی";
    case "AwaitingCompletion": return "در انتظار تکمیل";
    case "Active": return "فعال";
    case "SettlementPending": return "در انتظار تسویه";
    case "Settled": return "تسویه‌شده";
    case "CancellationPending": return "در انتظار فسخ";
    case "Cancelled": return "فسخ‌شده";
    default: return "نامشخص";
  }
}

export function parseContractFundingStatus(v: unknown, contractId: string): ContractFundingStatus | null {
  if (!isObject(v) || !isContractFundingId(v.contractId) || v.contractId.toLowerCase() !== contractId.toLowerCase() || typeof v.contractStatus !== "string" || !contractStates.has(v.contractStatus)) return null;
  if (v.role === "Tenant" && isArrears(v.arrears) && v.ownerSettlement === null && (v.contribution === null || isEvidence(v.contribution)))
    return { contractId: v.contractId, role: v.role, contribution: v.contribution, ownerSettlement: null, contractStatus: v.contractStatus, arrears: v.arrears };
  if (v.role === "Owner" && v.arrears === null && v.contribution === null && (v.ownerSettlement === null || isEvidence(v.ownerSettlement)))
    return { contractId: v.contractId, role: v.role, contribution: null, ownerSettlement: v.ownerSettlement, contractStatus: v.contractStatus, arrears: null };
  return null;
}
export function fundingStatusLabel(status: string) {
  switch (status) {
    case "NotRequired": return "بدون نیاز به پرداخت";
    case "NotStarted": return "هنوز ثبت نشده";
    case "Pending": return "در انتظار تأیید مالی";
    case "Unknown": return "نتیجه نامشخص";
    case "Failed": return "ناموفق";
    case "NeedsReview": return "نیازمند بررسی مالی";
    case "Confirmed": return "تأییدشده با سند مالی";
    default: return "نامشخص";
  }
}
