
export type RegistrationApplication = { creditApplicationId: string; status: string; updatedAtUtc: string };
export type ContractRegistration = {
  application: RegistrationApplication | null;
  identityVerified: boolean; phoneVerified: boolean; canCreateDraft: boolean;
  canVerifyIdentity: false; canLookupContract: false;
  registrationStatus: string; contractId: string | null;
};
const record = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
const id = (v: unknown): v is string => typeof v === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v);
const date = (v: unknown): v is string => typeof v === "string" && Number.isFinite(Date.parse(v));
const states = new Set(["NoApplication", "AwaitingPlan", "ProviderUnavailable", "Confirmed", "NeedsDocuments", "NeedsReview"]);
function application(v: unknown): v is RegistrationApplication {
  return record(v) && id(v.creditApplicationId) && typeof v.status === "string" && v.status.length > 0 && v.status.length < 100 && date(v.updatedAtUtc);
}
export function parseContractRegistration(v: unknown): ContractRegistration | null {
  if (!record(v) || (v.application !== null && !application(v.application)) ||
      typeof v.identityVerified !== "boolean" || typeof v.phoneVerified !== "boolean" ||
      (v.identityVerified && !v.phoneVerified) || v.canVerifyIdentity !== false || v.canLookupContract !== false ||
      typeof v.canCreateDraft !== "boolean" || v.canCreateDraft !== (v.application === null) ||
      typeof v.registrationStatus !== "string" || !states.has(v.registrationStatus) ||
      (v.registrationStatus === "NoApplication") !== (v.application === null) ||
      (v.registrationStatus === "Confirmed" ? !id(v.contractId) : v.contractId !== null)) return null;
  return { application: v.application, identityVerified: v.identityVerified, phoneVerified: v.phoneVerified,
    canCreateDraft: v.canCreateDraft, canVerifyIdentity: false, canLookupContract: false,
    registrationStatus: v.registrationStatus, contractId: v.contractId as string | null };
}
export function parseCustomerDraft(v: unknown): RegistrationApplication | null {
  if (!record(v) || !id(v.id) || v.status !== "Draft" || !date(v.updatedAtUtc)) return null;
  return { creditApplicationId: v.id, status: v.status, updatedAtUtc: v.updatedAtUtc };
}
export function registrationStatusLabel(status: string) {
  switch(status) {
    case "NoApplication": return "درخواستی ثبت نشده است";
    case "AwaitingPlan": return "در انتظار تکمیل مراحل پرونده";
    case "ProviderUnavailable": return "استعلام رسمی خودنویس هنوز در دسترس نیست";
    case "Confirmed": return "قرارداد با مستند معتبر ثبت شده است";
    case "NeedsDocuments": return "مدارک تکمیلی لازم است";
    default: return "نیازمند بررسی ثبت قرارداد";
  }
}
export function applicationStatusLabel(status: string) {
  switch(status) {
    case "Draft": return "پیش‌نویس";
    case "IdentityPending": return "در انتظار احراز هویت";
    case "OrganizationCheckPending": return "در انتظار بررسی سازمان";
    case "PlanSelectionPending": return "در انتظار انتخاب طرح";
    case "PropertyContractPending": return "در انتظار استعلام قرارداد";
    case "ExternalChecksPending": return "در انتظار بررسی تکمیلی";
    case "ExternalCheckIndeterminate": return "نتیجه بررسی نامشخص";
    case "NeedsDocuments": return "نیازمند مدارک";
    case "DecisionReady": return "آماده تأیید و ارسال به بانک";
    case "BankApprovalPending": return "در انتظار تأیید بانک";
    case "FundingPending": return "در انتظار تأمین مالی";
    case "ApprovedFunded": return "تأمین مالی شده";
    case "Rejected": return "رد شده";
    case "Withdrawn": return "انصراف داده شده";
    case "Expired": return "منقضی شده";
    default: return "وضعیت نامشخص";
  }
}

export function bankApprovalStatusLabel(status: string) {
  switch(status) {
    case "Approved": return "تأیید شده";
    case "Declined": return "رد شده";
    case "Indeterminate": return "نتیجه نامشخص";
    default: return "وضعیت نامشخص";
  }
}
