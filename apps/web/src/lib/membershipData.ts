// Membership catalog and immutable purchase snapshots share the same wire contract.
export type MembershipPlan = { id: string; revision: number; name: string; uses: number; capRial: string; feeRial: string };
export type MembershipPurchase = Omit<MembershipPlan, "revision"> & {
  planId: string; planRevision: number; capturedAtUtc: string; paidAtUtc: string | null;
  status: "Active" | "AwaitingPayment" | "Refunded" | "RequiresActivation"; usedCount: number; remainingUses: number;
};
export type MembershipPage<T> = { page: number; hasMore: boolean; items: T[] };
export type MembershipPurchasesPage = MembershipPage<MembershipPurchase> & { usageEnabled: boolean };
const record = (v: unknown): v is Record<string, unknown> => !!v && typeof v === "object" && !Array.isArray(v);
export const membershipId = (v: unknown): v is string => typeof v === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
const int = (v: unknown): v is number => typeof v === "number" && Number.isSafeInteger(v) && v >= 0;
const date = (v: unknown): v is string => typeof v === "string" && Number.isFinite(Date.parse(v));
export function membershipRial(v: unknown): bigint | null {
  if (typeof v !== "string" || !/^\d{1,40}(\.0{1,28})?$/.test(v)) return null;
  return BigInt(v.split(".")[0]);
}
function base(v: unknown): v is Record<string, unknown> & Omit<MembershipPlan, "revision"> {
  return record(v) && membershipId(v.id) && typeof v.name === "string" && v.name.trim().length > 0 && v.name.length <= 120 &&
    int(v.uses) && v.uses >= 1 && v.uses <= 100 && (membershipRial(v.capRial) ?? BigInt(0)) > BigInt(0) && membershipRial(v.feeRial) !== null;
}
function plan(v: unknown): v is MembershipPlan {
  return record(v) && base(v) && int(v.revision) && v.revision > 0;
}
function purchase(v: unknown): v is MembershipPurchase {
  if (!record(v) || !base(v) || !membershipId(v.planId) || !int(v.planRevision) || v.planRevision < 1 ||
      !date(v.capturedAtUtc) || !(v.paidAtUtc === null || date(v.paidAtUtc)) || !int(v.usedCount) ||
      !int(v.remainingUses) || v.usedCount > v.uses || v.remainingUses > v.uses) return false;
  if (v.status === "Active") return v.paidAtUtc !== null && (membershipRial(v.feeRial) ?? BigInt(0)) > BigInt(0) &&
    v.remainingUses === v.uses - v.usedCount;
  if (v.status === "Refunded") return v.paidAtUtc !== null && v.remainingUses === 0;
  if (v.status === "AwaitingPayment" || v.status === "RequiresActivation") return v.paidAtUtc === null && v.remainingUses === 0;
  return false;
}
function parsePage<T extends { id: string }>(v: unknown, expected: number, valid: (x: unknown) => x is T): MembershipPage<T> | null {
  if (!record(v) || !int(expected) || expected < 1 || expected > 10000 || v.page !== expected ||
      typeof v.hasMore !== "boolean" || !Array.isArray(v.items) || v.items.length > 25 ||
      !v.items.every(valid) || (v.hasMore && v.items.length !== 25)) return null;
  if (new Set(v.items.map(x => x.id)).size !== v.items.length) return null;
  return { page: expected, hasMore: v.hasMore, items: v.items };
}
export function parseMembershipPlans(v: unknown, expected: number) { return parsePage(v, expected, plan); }
export function parseMembershipPurchases(v: unknown, expected: number): MembershipPurchasesPage | null {
  if (!record(v) || typeof v.usageEnabled !== "boolean") return null;
  const page = parsePage(v, expected, purchase);
  return page ? { ...page, usageEnabled: v.usageEnabled } : null;
}
export function canUseMembership(item: MembershipPurchase, enabled: boolean, applicationStatus: unknown, approvedLoanRial: unknown) {
  const loan = membershipRial(approvedLoanRial), cap = membershipRial(item.capRial);
  return enabled && item.status === "Active" && item.remainingUses > 0 && applicationStatus === "ApprovedFunded" &&
    loan !== null && loan > BigInt(0) && cap !== null && loan <= cap;
}
// Only call with a verified current-case readiness response from the server.
export function canUseBoundMembership(item:MembershipPurchase,enabled:boolean,approvedLoanRial:unknown){
 const loan=membershipRial(approvedLoanRial),cap=membershipRial(item.capRial);
 return enabled&&item.status==="Active"&&!!item.paidAtUtc&&item.remainingUses>0&&loan!==null&&loan>0n&&cap!==null&&loan<=cap;
}
export function parseMembershipUsage(v: unknown) {
  if (!record(v) || (v.outcome !== "Used" && v.outcome !== "Existing") || !membershipId(v.usageId) ||
      !int(v.remainingUses) || v.remainingUses > 100) return null;
  return { outcome: v.outcome, usageId: v.usageId, remainingUses: v.remainingUses };
}
