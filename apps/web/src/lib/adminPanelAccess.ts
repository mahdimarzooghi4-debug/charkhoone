import { cache } from "react";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

export type StaffDirectoryPermissions = { canReadBanks: boolean; canReadOrganizations: boolean; canReadBrokerages: boolean };
export type StaffQueuePermissions = { canReadCaseQueue: boolean; canReadPaymentQueue: boolean };
export type AdminPanelAccess = { mode: "admin" } | { mode: "staff"; permissions: StaffDirectoryPermissions; operations: StaffQueuePermissions } | { mode: "denied" };
export function staffPanelPaths(access: AdminPanelAccess): string[] {
  if (access.mode !== "staff") return [];
  return ["/admin", ...(Object.values(access.permissions).some(Boolean) ? ["/admin/partners"] : []),
    ...(access.operations.canReadCaseQueue ? ["/admin/cases"] : []),
    ...(access.operations.canReadPaymentQueue ? ["/admin/payments"] : [])];
}
export function scopedAdminPanelEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED === "true";
}
// Per-render cache only. Never infer admin from failure or decode a browser token.
export const readAdminPanelAccess = cache(async (): Promise<AdminPanelAccess> => {
  if (!scopedAdminPanelEnabled()) return { mode: "admin" }; // Existing platform-admin-only ingress remains mandatory.
  try {
    const value = await pilotApiRequest<{ mode?: unknown; permissions?: Partial<StaffDirectoryPermissions>; operations?: Partial<StaffQueuePermissions> }>("/api/v1/internal-staff/directories/panel-access");
    if (value.mode === "admin") return { mode: "admin" };
    const p = value.permissions;
    const o = value.operations;
    if (value.mode === "staff" && p && o && typeof p.canReadBanks === "boolean" &&
        typeof p.canReadOrganizations === "boolean" && typeof p.canReadBrokerages === "boolean" &&
        typeof o.canReadCaseQueue === "boolean" && typeof o.canReadPaymentQueue === "boolean" &&
        (p.canReadBanks || p.canReadOrganizations || p.canReadBrokerages || o.canReadCaseQueue || o.canReadPaymentQueue))
      return { mode: "staff", permissions: { canReadBanks: p.canReadBanks, canReadOrganizations: p.canReadOrganizations, canReadBrokerages: p.canReadBrokerages },
        operations: { canReadCaseQueue: o.canReadCaseQueue, canReadPaymentQueue: o.canReadPaymentQueue } };
  } catch { /* Deny on unavailable or rejected authoritative context. */ }
  return { mode: "denied" };
});
