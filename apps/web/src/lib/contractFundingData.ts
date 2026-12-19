
export type FundingEvidence = { amountRial: string; status: string; confirmedAtUtc: string | null };
export type ContractFundingStatus = {
  contractId: string; role: "Tenant" | "Owner";
  contribution: FundingEvidence | null; ownerSettlement: FundingEvidence | null;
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
export function parseContractFundingStatus(v: unknown, contractId: string): ContractFundingStatus | null {
  if (!isObject(v) || !isContractFundingId(v.contractId) || v.contractId.toLowerCase() !== contractId.toLowerCase()) return null;
  if (v.role === "Tenant" && v.ownerSettlement === null && (v.contribution === null || isEvidence(v.contribution)))
    return { contractId: v.contractId, role: v.role, contribution: v.contribution, ownerSettlement: null };
  if (v.role === "Owner" && v.contribution === null && (v.ownerSettlement === null || isEvidence(v.ownerSettlement)))
    return { contractId: v.contractId, role: v.role, contribution: null, ownerSettlement: v.ownerSettlement };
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
