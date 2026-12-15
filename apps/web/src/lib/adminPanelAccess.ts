import { cache } from "react";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

export type StaffDirectoryPermissions = { canReadBanks: boolean; canReadOrganizations: boolean; canReadBrokerages: boolean };
export type AdminPanelAccess = { mode: "admin" } | { mode: "staff"; permissions: StaffDirectoryPermissions } | { mode: "denied" };
export function scopedAdminPanelEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED === "true";
}
// Per-render cache only. Never infer admin from failure or decode a browser token.
export const readAdminPanelAccess = cache(async (): Promise<AdminPanelAccess> => {
  if (!scopedAdminPanelEnabled()) return { mode: "admin" }; // Existing platform-admin-only ingress remains mandatory.
  try {
    const value = await pilotApiRequest<{ mode?: unknown; permissions?: Partial<StaffDirectoryPermissions> }>("/api/v1/internal-staff/directories/panel-access");
    if (value.mode === "admin") return { mode: "admin" };
    const p = value.permissions;
    if (value.mode === "staff" && p && typeof p.canReadBanks === "boolean" &&
        typeof p.canReadOrganizations === "boolean" && typeof p.canReadBrokerages === "boolean" &&
        (p.canReadBanks || p.canReadOrganizations || p.canReadBrokerages))
      return { mode: "staff", permissions: { canReadBanks: p.canReadBanks, canReadOrganizations: p.canReadOrganizations, canReadBrokerages: p.canReadBrokerages } };
  } catch { /* Deny on unavailable or rejected authoritative context. */ }
  return { mode: "denied" };
});
