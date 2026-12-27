import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import type { PartnerKind } from "@/lib/adminPartnerDirectory";

export const provisioningCategories = ["internal-staff","bank-manager","organization-manager","brokerage-manager","bank-staff","organization-staff","brokerage-staff"] as const;
export type ProvisioningCategory = typeof provisioningCategories[number];
export const provisioningLabels: Record<ProvisioningCategory,string> = {
  "internal-staff":"کارمند چارخونه","bank-manager":"مدیر بانک",
  "organization-manager":"مدیر سازمان","brokerage-manager":"مدیر کارگزاری",
  "bank-staff":"کارمند بانک","organization-staff":"کارمند سازمان","brokerage-staff":"کارمند کارگزاری",
};
export function isProvisioningCategory(value: unknown): value is ProvisioningCategory {
  return typeof value === "string" && provisioningCategories.some(category => category === value);
}
export function provisioningPartnerKind(category: ProvisioningCategory): PartnerKind | null {
  switch (category) {
    case "bank-manager": case "bank-staff": return "banks";
    case "organization-manager": case "organization-staff": return "organizations";
    case "brokerage-manager": case "brokerage-staff": return "brokerages";
    default: return null;
  }
}
export function canonicalStaffMobile(value: unknown): string | null {
  if (typeof value !== "string" || value.length > 64) return null;
  const normalized = value.trim().replace(/[۰-۹]/g, ch => String(ch.charCodeAt(0)-0x06f0))
    .replace(/[٠-٩]/g, ch => String(ch.charCodeAt(0)-0x0660));
  return /^09[0-9]{9}$/.test(normalized) ? normalized : null;
}
export function provisioningEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_ACCOUNT_PROVISIONING_ENABLED === "true";
}
export function scopedStaffProvisioningEnabled(){return process.env.CHARKHOONE_ADMIN_PARTNER_STAFF_PROVISIONING_ENABLED==="true";}
export type ProvisioningResult = { id: string; category: ProvisioningCategory; partnerId: string|null;
  state: "pending"|"created"|"conflict"|"unknown"; subject: string|null; staffDisplayName?:string|null; mobileRegistered: true; mobileVerified: boolean; passwordConfirmed?: boolean; activationState?: "not_started"|"pending"|"activated"|"unknown"; activationAvailable?: boolean; activationAuthorized: false;
  accountState?: "enabled"|"disabled"|"missing"|"unavailable"|null; internalUserId?: string|null; bindingAvailable?: boolean };
export function readProvisioning(id: string) {
  if (!provisioningEnabled() || !isUuid(id)) throw new Error("Provisioning unavailable");
  return pilotApiRequest<ProvisioningResult>(`/api/v1/admin/users/provisioning/${id}`);
}

export { scopedAppointmentTarget } from "@/lib/adminProvisioningScope";

export type ProvisioningSummary = Pick<ProvisioningResult, "id" | "category" | "state" | "subject" | "activationState"> & {
  partnerName: string | null; staffDisplayName?:string|null; requestedAtUtc: string;
};
export function listProvisioning(page: number) {
  if (!provisioningEnabled() || !Number.isInteger(page) || page < 1 || page > 10000) throw new Error("Provisioning unavailable");
  return pilotApiRequest<{items: ProvisioningSummary[]; page:number; hasMore:boolean}>(`/api/v1/admin/users/provisioning?page=${page}`);
}
export function provisioningStatus(row: Pick<ProvisioningResult, "state" | "activationState">) {
  if (row.state === "conflict") return "تعارض در ساخت حساب";
  if (row.state !== "created") return "نتیجه ساخت نیازمند بررسی";
  if (row.activationState === "activated") return "فعال‌سازی اولیه ثبت شده";
  if (row.activationState === "pending" || row.activationState === "unknown") return "نتیجه فعال‌سازی نیازمند بررسی";
  return "در انتظار تکمیل احراز هویت و فعال‌سازی";
}
