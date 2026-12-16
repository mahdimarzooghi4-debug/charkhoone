// Presentation vocabulary only: preserve the domain's exact enum values.
export const caseStatusLabels = {
  Draft: "پیش‌نویس",
  IdentityPending: "در انتظار احراز هویت",
  OrganizationCheckPending: "در انتظار بررسی سازمان",
  PlanSelectionPending: "در انتظار انتخاب طرح",
  PropertyContractPending: "در انتظار قرارداد ملک",
  ExternalChecksPending: "در انتظار استعلام‌ها",
  ExternalCheckIndeterminate: "نتیجه استعلام نامشخص",
  NeedsDocuments: "نیازمند تکمیل مدارک",
  DecisionReady: "آماده تصمیم‌گیری",
  BankApprovalPending: "در انتظار تأیید بانک",
  FundingPending: "در انتظار تأمین مالی",
  ApprovedFunded: "تأمین مالی تکمیل‌شده",
  Rejected: "ردشده",
  Withdrawn: "انصراف داده‌شده",
  Expired: "منقضی‌شده",
} as const;
export const caseStatusFilters = [
  { value: "", label: "همه وضعیت‌ها" },
  ...Object.entries(caseStatusLabels).map(([value, label]) => ({ value, label })),
];
const statusLabels: Record<string, string> = {
  ...caseStatusLabels,
  AwaitingFunding: "در انتظار تأمین مالی",
  AwaitingCompletion: "در انتظار تکمیل قرارداد",
  Active: "فعال",
  SettlementPending: "در انتظار تسویه",
  Settled: "تسویه‌شده",
  CancellationPending: "در انتظار لغو",
  Cancelled: "لغوشده",
  Pending: "در انتظار",
  Verified: "تأییدشده",
  Approved: "تأییدشده",
  Confirmed: "تأییدشده",
  Succeeded: "موفق",
  Unknown: "نامشخص",
  Indeterminate: "نتیجه نامشخص",
  Failed: "ناموفق",
  Declined: "ردشده",
  Valid: "معتبر",
  Invalid: "نامعتبر",
};
const operationLabels: Record<string, string> = {
  Identity: "احراز هویت",
  PropertyContract: "قرارداد ملک",
  CreditEligibility: "اعتبارسنجی",
  BankFunding: "تأمین مالی بانکی",
  TenantContributionFunding: "تأمین سهم مستأجر",
};
export function formatCaseStatus(value: string | null | undefined) {
  if (!value) return "—";
  return Object.hasOwn(statusLabels, value) ? statusLabels[value] : "وضعیت ثبت‌شده: " + value;
}
export function formatCaseOperation(value: string | null | undefined) {
  if (!value) return "—";
  return Object.hasOwn(operationLabels, value) ? operationLabels[value] : "اقدام ثبت‌شده: " + value;
}
export function caseStatusTone(value: string | null | undefined): "success" | "warning" | "neutral" | "danger" {
  if (!value) return "neutral";
  if (["Failed", "Declined", "Rejected", "Invalid", "Expired"].includes(value)) return "danger";
  if (["IdentityPending", "OrganizationCheckPending", "PlanSelectionPending", "PropertyContractPending",
    "ExternalChecksPending", "ExternalCheckIndeterminate", "NeedsDocuments", "BankApprovalPending",
    "FundingPending", "AwaitingFunding", "AwaitingCompletion", "SettlementPending", "CancellationPending",
    "Pending", "Unknown", "Indeterminate"].includes(value)) return "warning";
  if (["ApprovedFunded", "Active", "Settled", "Verified", "Approved", "Confirmed", "Succeeded", "Valid"].includes(value)) return "success";
  return "neutral";
}
