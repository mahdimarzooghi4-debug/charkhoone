import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import type { PartnerKind } from "@/lib/adminPartnerDirectory";

export const provisioningCategories = ["internal-staff","bank-manager","organization-manager","brokerage-manager"] as const;
export type ProvisioningCategory = typeof provisioningCategories[number];
export const provisioningLabels: Record<ProvisioningCategory,string> = {
  "internal-staff":"کارکنان داخلی چارخونه","bank-manager":"مدیر بانک",
  "organization-manager":"مدیر سازمان","brokerage-manager":"مدیر کارگزاری",
};
export function isProvisioningCategory(value: unknown): value is ProvisioningCategory {
  return typeof value === "string" && provisioningCategories.some(category => category === value);
}
export function provisioningPartnerKind(category: ProvisioningCategory): PartnerKind | null {
  switch (category) {
    case "bank-manager": return "banks";
    case "organization-manager": return "organizations";
    case "brokerage-manager": return "brokerages";
    default: return null;
  }
}
export function provisioningEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_ACCOUNT_PROVISIONING_ENABLED === "true";
}
export type ProvisioningResult = { id: string; category: ProvisioningCategory; partnerId: string|null;
  state: "pending"|"created"|"conflict"|"unknown"; subject: string|null; activationAuthorized: false };
export function readProvisioning(id: string) {
  if (!provisioningEnabled() || !isUuid(id)) throw new Error("Provisioning unavailable");
  return pilotApiRequest<ProvisioningResult>(`/api/v1/admin/users/provisioning/${id}`);
}
