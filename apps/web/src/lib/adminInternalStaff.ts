import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";

export type InternalStaffEntry = { id: string; userId: string; displayName?:string|null; nominatedAtUtc: string; cancelledAtUtc: string | null };
export type InternalStaffPage = { items: InternalStaffEntry[]; page: number; pageSize: number; hasMore: boolean };
export type DirectoryPermissions = { canReadBanks: boolean; canReadOrganizations: boolean; canReadBrokerages: boolean };
export type DirectoryGrant = DirectoryPermissions & { nominationId: string; userId: string; revision: number; authorizedAtUtc: string; revokedAtUtc: string | null };
export type InternalStaffAction = "nominate" | "cancel" | "grant" | "revoke" | "change";

export function internalStaffWebEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_INTERNAL_STAFF_ENABLED === "true";
}
function base() {
  if (!internalStaffWebEnabled()) throw new Error("Internal staff management unavailable");
  return "/api/v1/admin/internal-staff/nomination";
}
export function listInternalStaff(page: number) {
  if (!Number.isSafeInteger(page) || page < 1 || page > 10000) throw new Error("Invalid page");
  return pilotApiRequest<InternalStaffPage>(base() + `?page=${page}&pageSize=25`);
}
export function readDirectoryGrant(id: string) {
  if (!isUuid(id)) throw new Error("Invalid nomination");
  return pilotApiRequest<DirectoryGrant>(base() + `/${id}/directory-permissions`);
}
export function mutateInternalStaff(id: string, action: InternalStaffAction, userId?: string, permissions?: DirectoryPermissions, expectedRevision?: number) {
  if (!isUuid(id)) throw new Error("Invalid nomination");
  const path = base() + "/" + id;
  const json = (body: object): RequestInit => ({ method: "PUT", headers: { "content-type": "application/json" }, body: JSON.stringify(body) });
  switch (action) {
    case "nominate":
      if (!isUuid(userId)) throw new Error("Invalid user ID");
      return pilotApiRequest<InternalStaffEntry>(path, json({ userId }));
    case "cancel": return pilotApiRequest<InternalStaffEntry>(path + "/cancel", { method: "POST" });
    case "grant":
      if (!permissions || !Object.values(permissions).some(Boolean)) throw new Error("Invalid permissions");
      return pilotApiRequest<void>(path + "/directory-permissions", json(permissions));
    case "change":
      if (!permissions || !Object.values(permissions).some(Boolean) || typeof expectedRevision !== "number" ||
          !Number.isSafeInteger(expectedRevision) || expectedRevision < 1) throw new Error("Invalid permission change");
      return pilotApiRequest<void>(path + "/directory-permissions/change", {
        method: "POST", headers: { "content-type": "application/json" },
        body: JSON.stringify({ ...permissions, expectedRevision }),
      });
    case "revoke": return pilotApiRequest<void>(path + "/directory-permissions/revoke", { method: "POST" });
    default: throw new Error("Invalid action");
  }
}

export const operationKeys = ["cases.queue.read", "payments.queue.read", "users.directory.read", "users.account.create", "cases.detail.read","payments.detail.read"] as const;
export type OperationKey = (typeof operationKeys)[number];
export type OperationGrant = { capability: OperationKey; revision: number; allowed: boolean };
export function isOperationKey(value: unknown): value is OperationKey {
  return typeof value === "string" && operationKeys.some(key => key === value);
}
export function operationWebEnabled() {
  return internalStaffWebEnabled() && process.env.CHARKHOONE_ADMIN_OPERATION_PERMISSIONS_ENABLED === "true";
}
export function paymentDetailPermissionWebEnabled() {
  return operationWebEnabled()&&process.env.CHARKHOONE_ADMIN_PAYMENT_DETAIL_PERMISSIONS_ENABLED==="true";
}
export async function readOperationGrants(id: string): Promise<OperationGrant[]> {
  if (!operationWebEnabled() || !isUuid(id)) throw new Error("Operation permissions unavailable");
  const result = await pilotApiRequest<{ items: OperationGrant[] }>(base() + `/${id}/operation-permissions`);
  if (!Array.isArray(result.items) || result.items.some(item => !isOperationKey(item.capability) ||
      !Number.isSafeInteger(item.revision) || item.revision < 1 || typeof item.allowed !== "boolean") ||
      new Set(result.items.map(item => item.capability)).size !== result.items.length) throw new Error("Invalid operation permissions");
  return result.items;
}
export function setOperationGrant(id: string, key: OperationKey, expectedRevision: number, allowed: boolean) {
  if (!operationWebEnabled() || (key==="payments.detail.read"&&!paymentDetailPermissionWebEnabled())|| !isUuid(id) || !isOperationKey(key) ||
      !Number.isSafeInteger(expectedRevision) || expectedRevision < 0 || typeof allowed !== "boolean")
    throw new Error("Invalid operation permission");
  return pilotApiRequest<void>(base() + `/${id}/operation-permissions/${key}`, {
    method: "PUT", headers: { "content-type": "application/json" }, body: JSON.stringify({ expectedRevision, allowed })
  });
}
