// Presentation only; no change to payment states or accounting.
export const paymentStatusLabels = {
  Created: "ایجادشده",
  Pending: "در انتظار",
  Unknown: "نامشخص",
  ReconciliationRequired: "نیازمند تطبیق",
  Succeeded: "موفق",
  Failed: "ناموفق",
  ArrearsBlocked: "مسدود به‌دلیل بدهی",
  Reversed: "برگشت‌خورده",
} as const;
export const paymentStatusFilters = [
  { value: "", label: "همه وضعیت‌ها" },
  ...Object.entries(paymentStatusLabels).map(([value, label]) => ({ value, label })),
];
export function formatPaymentStatus(value: string | null) {
  if (!value) return "—";
  return Object.hasOwn(paymentStatusLabels, value)
    ? paymentStatusLabels[value as keyof typeof paymentStatusLabels] : "وضعیت ثبت‌شده: " + value;
}
const paymentKindLabels: Record<string, string> = {
  OwnerPayment: "پرداخت به مالک",
  BankInterest: "سود بانکی",
  OwnerSettlement: "تسویه مالک",
  TenantPayment: "پرداخت مستأجر",
  BankFunding: "تأمین مالی بانکی",
};
export function formatPaymentKind(value: string) {
  return Object.hasOwn(paymentKindLabels, value) ? paymentKindLabels[value] : "نوع ثبت‌شده: " + value;
}
export function paymentStatusTone(value: string | null): "success" | "warning" | "danger" | "neutral" {
  if (value === "Succeeded") return "success";
  if (value === "Failed" || value === "ArrearsBlocked") return "danger";
  if (["Created", "Pending", "Unknown", "ReconciliationRequired"].includes(value ?? "")) return "warning";
  return "neutral";
}
