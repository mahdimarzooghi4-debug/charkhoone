export type StaffDirectoryPermissions = { canReadBanks: boolean; canReadOrganizations: boolean; canReadBrokerages: boolean };
export type StaffQueuePermissions = { canReadCaseQueue: boolean; canReadPaymentQueue: boolean; canReadUserDirectory: boolean; canCreateUser: boolean; canReadCaseDetail: boolean; canReadPaymentDetail?: boolean };
export type AdminPanelAccess = { mode: "admin" } | { mode: "staff"; permissions: StaffDirectoryPermissions; operations: StaffQueuePermissions } | { mode: "denied" };

export function parseAdminPanelAccess(value: unknown): AdminPanelAccess {
  if (!value || typeof value !== "object") return { mode: "denied" };
  const v = value as { mode?: unknown; permissions?: Partial<StaffDirectoryPermissions>; operations?: Partial<StaffQueuePermissions> };
  if (v.mode === "admin") return { mode: "admin" };
  const p = v.permissions;
  const o = v.operations;
  if (v.mode === "staff" && p && o && typeof p.canReadBanks === "boolean" &&
      typeof p.canReadOrganizations === "boolean" && typeof p.canReadBrokerages === "boolean" &&
      typeof o.canReadCaseQueue === "boolean" && typeof o.canReadPaymentQueue === "boolean" && typeof o.canReadUserDirectory === "boolean" && typeof o.canCreateUser === "boolean" && typeof o.canReadCaseDetail === "boolean" &&
      (o.canReadPaymentDetail===undefined||typeof o.canReadPaymentDetail==="boolean") &&
      (p.canReadBanks || p.canReadOrganizations || p.canReadBrokerages || o.canReadCaseQueue || o.canReadPaymentQueue || o.canReadUserDirectory || o.canReadCaseDetail || o.canReadPaymentDetail===true))
    return { mode: "staff", permissions: { canReadBanks: p.canReadBanks, canReadOrganizations: p.canReadOrganizations, canReadBrokerages: p.canReadBrokerages },
      operations: { canReadCaseQueue: o.canReadCaseQueue, canReadPaymentQueue: o.canReadPaymentQueue, canReadUserDirectory: o.canReadUserDirectory, canCreateUser: false, canReadCaseDetail: o.canReadCaseDetail, canReadPaymentDetail:o.canReadPaymentDetail===true } };
  return { mode: "denied" };
}

export function staffPanelPaths(access: AdminPanelAccess): string[] {
  if (access.mode !== "staff") return [];
  return ["/admin", ...(access.operations.canReadUserDirectory ? ["/admin/users"] : []), ...(Object.values(access.permissions).some(Boolean) ? ["/admin/partners"] : []),
    ...(access.operations.canReadCaseQueue ? ["/admin/cases"] : []),
    ...(access.operations.canReadPaymentQueue ? ["/admin/payments"] : [])];
}

export function isAdminLoginPath(path: string): boolean {
  return path === "/admin/login" || path === "/admin/login/failed";
}

export function isCaseDetailPath(path: string): boolean {
  return /^\/admin\/cases\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(path);
}

export function isPaymentDetailPath(path: string): boolean {
  return /^\/admin\/payments\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(path);
}

// Exact normalized path matching; named read routes and explicit action grants only.
export function mayEnterAdminRoute(access: AdminPanelAccess, path: string, method: string): boolean {
  if (method === "POST" && path === "/admin/api/users") return false;
  if (access.mode === "admin") return true;
  return (method === "GET" || method === "HEAD") &&
    (isAdminLoginPath(path) || staffPanelPaths(access).includes(path) ||
      (access.mode === "staff" && access.operations.canReadCaseDetail && isCaseDetailPath(path)) ||
      (access.mode === "staff" && access.operations.canReadPaymentDetail===true && isPaymentDetailPath(path)));
}

// Native POST is a gateway contract, not a frontend navigation or a role grant.
export function mayShowNativeAdminLogout(previewMode: boolean, scopedMode: boolean,
  nativeGatewayConfirmed: boolean, scopedGatewayConfirmed: boolean) {
  return !previewMode && nativeGatewayConfirmed && (!scopedMode || scopedGatewayConfirmed);
}
