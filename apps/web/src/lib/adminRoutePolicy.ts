export type StaffDirectoryPermissions = { canReadBanks: boolean; canReadOrganizations: boolean; canReadBrokerages: boolean };
export type StaffQueuePermissions = { canReadCaseQueue: boolean; canReadPaymentQueue: boolean; canReadUserDirectory: boolean; canCreateUser: boolean };
export type AdminPanelAccess = { mode: "admin" } | { mode: "staff"; permissions: StaffDirectoryPermissions; operations: StaffQueuePermissions } | { mode: "denied" };

export function parseAdminPanelAccess(value: unknown): AdminPanelAccess {
  if (!value || typeof value !== "object") return { mode: "denied" };
  const v = value as { mode?: unknown; permissions?: Partial<StaffDirectoryPermissions>; operations?: Partial<StaffQueuePermissions> };
  if (v.mode === "admin") return { mode: "admin" };
  const p = v.permissions;
  const o = v.operations;
  if (v.mode === "staff" && p && o && typeof p.canReadBanks === "boolean" &&
      typeof p.canReadOrganizations === "boolean" && typeof p.canReadBrokerages === "boolean" &&
      typeof o.canReadCaseQueue === "boolean" && typeof o.canReadPaymentQueue === "boolean" && typeof o.canReadUserDirectory === "boolean" && typeof o.canCreateUser === "boolean" &&
      (p.canReadBanks || p.canReadOrganizations || p.canReadBrokerages || o.canReadCaseQueue || o.canReadPaymentQueue || o.canReadUserDirectory || o.canCreateUser))
    return { mode: "staff", permissions: { canReadBanks: p.canReadBanks, canReadOrganizations: p.canReadOrganizations, canReadBrokerages: p.canReadBrokerages },
      operations: { canReadCaseQueue: o.canReadCaseQueue, canReadPaymentQueue: o.canReadPaymentQueue, canReadUserDirectory: o.canReadUserDirectory, canCreateUser: o.canCreateUser } };
  return { mode: "denied" };
}

export function staffPanelPaths(access: AdminPanelAccess): string[] {
  if (access.mode !== "staff") return [];
  return ["/admin", ...((access.operations.canReadUserDirectory || access.operations.canCreateUser) ? ["/admin/users"] : []), ...(Object.values(access.permissions).some(Boolean) ? ["/admin/partners"] : []),
    ...(access.operations.canReadCaseQueue ? ["/admin/cases"] : []),
    ...(access.operations.canReadPaymentQueue ? ["/admin/payments"] : [])];
}

export function isAdminLoginPath(path: string): boolean {
  return path === "/admin/login" || path === "/admin/login/failed";
}

// Exact normalized path matching; no prefix-based staff permissions, no staff actions.
export function mayEnterAdminRoute(access: AdminPanelAccess, path: string, method: string): boolean {
  if (access.mode === "admin") return true;
  if (access.mode === "staff" && method === "POST" && path === "/admin/api/users")
    return access.operations.canCreateUser;
  return (method === "GET" || method === "HEAD") &&
    (isAdminLoginPath(path) || staffPanelPaths(access).includes(path));
}
