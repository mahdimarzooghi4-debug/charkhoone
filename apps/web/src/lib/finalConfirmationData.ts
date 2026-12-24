
export type ConfirmationMonth = { month: number; dueAtUtc: string; amountRial: string };
export type FinalTerms = { persianStartYear: number; persianStartMonth: number; persianStartDay: number; termMonths: number;
  cashDepositRial: string; monthlyRentRial: string; fullDepositEquivalentRial: string;
  bankApprovedLoanRial: string | null; tenantContributionRial: string | null; schedule: ConfirmationMonth[] };
export type FinalConfirmation = { contractId: string; role: "Tenant" | "Owner"; contractStatus: string;
  enabled: boolean; canConfirm: boolean; selfConfirmed: boolean; otherConfirmed: boolean; revision: string | null; terms: FinalTerms | null };
const record = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
export const confirmationId = (v: unknown): v is string => typeof v === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
export const confirmationRevision = (v: unknown): v is string => typeof v === "string" && /^[0-9a-f]{64}$/.test(v);
const money = (v: unknown): v is string => typeof v === "string" && /^\d{1,40}$/.test(v);
const int = (v: unknown, min:number, max:number): v is number => typeof v === "number" && Number.isSafeInteger(v) && v >= min && v <= max;
const states = new Set(["Draft","AwaitingFunding","AwaitingCompletion","Active","SettlementPending","Settled","CancellationPending","Cancelled"]);
function month(v: unknown): v is ConfirmationMonth {
  return record(v) && int(v.month,1,12) && typeof v.dueAtUtc === "string" && Number.isFinite(Date.parse(v.dueAtUtc)) && money(v.amountRial);
}
function terms(v: unknown, role: "Tenant" | "Owner"): v is FinalTerms {
  if (!record(v) || !int(v.persianStartYear,1,9999) || !int(v.persianStartMonth,1,12) || !int(v.persianStartDay,1,31) ||
      v.termMonths !== 12 || !money(v.cashDepositRial) || !money(v.monthlyRentRial) || !money(v.fullDepositEquivalentRial) ||
      !Array.isArray(v.schedule) || v.schedule.length !== 12 || !v.schedule.every(month) ||
      !v.schedule.every((m,i,items) => m.month === i+1 && (i === 0 || Date.parse(m.dueAtUtc) > Date.parse(items[i-1].dueAtUtc)))) return false;
  return role === "Owner" ? v.bankApprovedLoanRial === null && v.tenantContributionRial === null :
    money(v.bankApprovedLoanRial) && money(v.tenantContributionRial) && BigInt(v.bankApprovedLoanRial) + BigInt(v.tenantContributionRial) === BigInt(v.fullDepositEquivalentRial);
}
export function parseFinalConfirmation(v: unknown, contractId: string): FinalConfirmation | null {
  if (!record(v) || !confirmationId(v.contractId) || v.contractId.toLowerCase() !== contractId.toLowerCase() ||
      (v.role !== "Tenant" && v.role !== "Owner") || typeof v.contractStatus !== "string" || !states.has(v.contractStatus) ||
      typeof v.enabled !== "boolean" || typeof v.canConfirm !== "boolean" || typeof v.selfConfirmed !== "boolean" || typeof v.otherConfirmed !== "boolean") return null;
  if (v.terms === null) {
    if (v.revision !== null || v.canConfirm || v.selfConfirmed || v.otherConfirmed) return null;
  } else if (!terms(v.terms,v.role) || !confirmationRevision(v.revision)) return null;
  if (v.canConfirm && (!v.enabled || v.selfConfirmed || v.terms === null || v.contractStatus !== "AwaitingCompletion")) return null;
  return {contractId:v.contractId,role:v.role,contractStatus:v.contractStatus,enabled:v.enabled,canConfirm:v.canConfirm,
    selfConfirmed:v.selfConfirmed,otherConfirmed:v.otherConfirmed,revision:v.revision as string|null,terms:v.terms};
}
export function confirmedResult(v: unknown, contractId: string) {
  return record(v) && v.contractId === contractId && (v.outcome === "Confirmed" || v.outcome === "AlreadyConfirmed");
}
