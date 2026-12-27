import { bankGrantOperation,bankGrantSegment,parseBankAdminGrant,type BankAdminCapability,type BankAdminGrantAction } from "@/lib/bankAdminGrantData";
import { pilotApiRequest, isAdminPreviewMode } from "@/lib/pilotOperations";

export type PeopleKind = "banks" | "organizations";
export type Nomination = { id: string; partnerId: string; userId: string; nominatedAtUtc: string; cancelledAtUtc: string | null };
export type NominationPage = { items: Nomination[]; page: number; pageSize: number; hasMore: boolean };
export type Delegation = { nominationId: string; userId: string; canList: boolean; canNominate: boolean; canCancel: boolean; authorizedAtUtc: string; revokedAtUtc: string | null };
export type PeopleAction = "manager-nominate" | "manager-cancel" | "staff-nominate" | "staff-cancel" | "grant" | "revoke" | BankAdminGrantAction | "organization-read-grant" | "organization-read-revoke" | "organization-beneficiary-grant" | "organization-beneficiary-revoke";
export function isPeopleKind(value: unknown): value is PeopleKind { return value === "banks" || value === "organizations"; }
export function isUuid(value: unknown): value is string {
  return typeof value === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) && value !== "00000000-0000-0000-0000-000000000000";
}
export function peopleWebEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_PARTNER_PEOPLE_ENABLED === "true";
}
export function bankGrantWebEnabled() { return peopleWebEnabled() && process.env.CHARKHOONE_ADMIN_BANK_READ_GRANTS_ENABLED === "true"; }
export function organizationGrantWebEnabled(){return peopleWebEnabled()&&process.env.CHARKHOONE_ADMIN_ORGANIZATION_READ_GRANTS_ENABLED==="true";}
export function organizationBeneficiaryGrantWebEnabled(){return peopleWebEnabled()&&process.env.CHARKHOONE_ADMIN_ORGANIZATION_BENEFICIARY_GRANTS_ENABLED==="true";}
export async function organizationAdminGrant(partner:string,nomination:string,user:string,beneficiary=false){
 if(!(beneficiary?organizationBeneficiaryGrantWebEnabled():organizationGrantWebEnabled())||!isUuid(nomination)||!isUuid(user))throw new Error("Unavailable");
 const value=await pilotApiRequest<unknown>(base("organizations",partner)+`/manager-nominations/${nomination}/${beneficiary?"organization-beneficiary-grant":"organization-read-grant"}`);
 if(!value||typeof value!=="object")throw new Error("Invalid response");const r=value as Record<string,unknown>;
 if(r.partnerId!==partner||r.nominationId!==nomination||r.userId!==user||typeof r.authorizedAtUtc!=="string"||!Number.isFinite(Date.parse(r.authorizedAtUtc))||(r.revokedAtUtc!==null&&(typeof r.revokedAtUtc!=="string"||!Number.isFinite(Date.parse(r.revokedAtUtc)))))throw new Error("Invalid response");
 return {authorizedAtUtc:r.authorizedAtUtc,revokedAtUtc:r.revokedAtUtc as string|null};
}
function base(kind: PeopleKind, partner: string) {
  if (!peopleWebEnabled() || !isPeopleKind(kind) || !isUuid(partner)) throw new Error("Partner people unavailable");
  return `/api/v1/admin/${kind}/${partner}`;
}
export function currentManager(kind: PeopleKind, partner: string) {
  return pilotApiRequest<Nomination>(base(kind, partner) + "/manager-nominations/current");
}
export function staffNominations(kind: PeopleKind, partner: string, page: number) {
  return pilotApiRequest<NominationPage>(base(kind, partner) + `/staff-nominations?page=${page}&pageSize=25`);
}
export function staffDelegation(kind: PeopleKind, partner: string, nomination: string) {
  if (!isUuid(nomination)) throw new Error("Invalid nomination");
  return pilotApiRequest<Delegation>(base(kind, partner) + `/manager-nominations/${nomination}/staff-delegation`);
}
export async function bankAdminGrant(partner:string,nomination:string,userId:string,capability:BankAdminCapability) {
  if(!bankGrantWebEnabled()||!isUuid(nomination)||!isUuid(userId))throw new Error("Bank grant unavailable");
  const value=await pilotApiRequest<unknown>(base("banks",partner)+`/manager-nominations/${nomination}/${bankGrantSegment(capability)}`);
  const result=parseBankAdminGrant(value,capability,nomination,userId);
  if(!result)throw new Error("Bank grant readback invalid");
  return result;
}
export function mutatePeople(kind: PeopleKind, partner: string, nomination: string, action: PeopleAction,
  userId?: string, permissions?: { canList: boolean; canNominate: boolean; canCancel: boolean }) {
  if (!isUuid(nomination)) throw new Error("Invalid nomination");
  const prefix = base(kind, partner);
  const manager = prefix + `/manager-nominations/${nomination}`;
  const staff = prefix + `/staff-nominations/${nomination}`;
  const json = (body: object): RequestInit => ({ method: "PUT", headers: { "content-type": "application/json" }, body: JSON.stringify(body) });
  const bankOp=bankGrantOperation(action);
  if(bankOp){
    if(kind!=="banks"||!bankGrantWebEnabled())throw new Error("Bank grant unavailable");
    return pilotApiRequest<void>(manager+"/"+bankOp.segment+(bankOp.revoke?"/revoke":""),{method:bankOp.revoke?"POST":"PUT"});
  }
  if(action==="organization-read-grant"||action==="organization-read-revoke"){if(kind!=="organizations"||!organizationGrantWebEnabled())throw new Error("Unavailable");return pilotApiRequest<void>(manager+"/organization-read-grant"+(action==="organization-read-revoke"?"/revoke":""),{method:action==="organization-read-revoke"?"POST":"PUT"});}
  if(action==="organization-beneficiary-grant"||action==="organization-beneficiary-revoke"){if(kind!=="organizations"||!organizationBeneficiaryGrantWebEnabled())throw new Error("Unavailable");return pilotApiRequest<void>(manager+"/organization-beneficiary-grant"+(action==="organization-beneficiary-revoke"?"/revoke":""),{method:action==="organization-beneficiary-revoke"?"POST":"PUT"});}
  switch (action) {
    case "manager-nominate":
    case "staff-nominate":
      if (!isUuid(userId)) throw new Error("Invalid user ID");
      return pilotApiRequest<Nomination>(action === "manager-nominate" ? manager : staff, json({ userId }));
    case "manager-cancel": return pilotApiRequest<Nomination>(manager + "/cancel", { method: "POST" });
    case "staff-cancel": return pilotApiRequest<Nomination>(staff + "/cancel", { method: "POST" });
    case "grant":
      if (!permissions || !(permissions.canList || permissions.canNominate || permissions.canCancel)) throw new Error("Invalid permissions");
      return pilotApiRequest<void>(manager + "/staff-delegation", json(permissions));
    case "revoke": return pilotApiRequest<void>(manager + "/staff-delegation/revoke", { method: "POST" });
    default: throw new Error("Invalid action");
  }
}
