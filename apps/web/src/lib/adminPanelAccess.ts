import { cache } from "react";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";
import { parseAdminPanelAccess, type AdminPanelAccess } from "@/lib/adminRoutePolicy";
export { staffPanelPaths } from "@/lib/adminRoutePolicy";
export type { AdminPanelAccess, StaffDirectoryPermissions, StaffQueuePermissions } from "@/lib/adminRoutePolicy";

export function scopedAdminPanelEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED === "true";
}
// Per-render cache only. Never infer admin from failure or decode a browser token.
export const readAdminPanelAccess = cache(async (): Promise<AdminPanelAccess> => {
  if (!scopedAdminPanelEnabled()) return { mode: "admin" }; // Existing platform-admin-only ingress remains mandatory.
  try {
    return parseAdminPanelAccess(await pilotApiRequest<unknown>("/api/v1/internal-staff/directories/panel-access"));
  } catch { return { mode: "denied" }; }
});
