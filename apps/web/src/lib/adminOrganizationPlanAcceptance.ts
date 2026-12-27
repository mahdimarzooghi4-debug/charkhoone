import {currentManager,isUuid,peopleWebEnabled} from "@/lib/adminPartnerPeople";
import {pilotApiRequest,PilotApiError} from "@/lib/pilotOperations";
export function organizationPlanAcceptanceGrantWebEnabled():boolean{
  return peopleWebEnabled()&&process.env.CHARKHOONE_ADMIN_ORGANIZATION_PLAN_ACCEPTANCE_GRANTS_ENABLED==="true";
}
export async function readOrganizationPlanAcceptanceGrant(partner:string){
  if(!organizationPlanAcceptanceGrantWebEnabled()||!isUuid(partner))throw new Error("unavailable");
  const manager=await currentManager("organizations",partner);
  if(!manager||!isUuid(manager.id)||!isUuid(manager.userId)||manager.partnerId!==partner||manager.cancelledAtUtc!==null)throw new Error("unavailable");
  const path="/api/v1/admin/organizations/"+partner+"/manager-nominations/"+manager.id+"/organization-plan-acceptance-grant";
  try{
    const value=await pilotApiRequest<unknown>(path);
    if(!value||typeof value!=="object"||Array.isArray(value))throw new Error("invalid grant");
    const v=value as Record<string,unknown>;
    if(v.partnerId!==partner||v.nominationId!==manager.id||v.userId!==manager.userId||typeof v.authorizedAtUtc!=="string"||
      !Number.isFinite(Date.parse(v.authorizedAtUtc))||(v.revokedAtUtc!==null&&
      (typeof v.revokedAtUtc!=="string"||!Number.isFinite(Date.parse(v.revokedAtUtc)))))throw new Error("invalid grant");
    return {nominationId:manager.id,state:v.revokedAtUtc===null?"active":"revoked"} as const;
  }catch(error){
    if(error instanceof PilotApiError&&error.status===404)return {nominationId:manager.id,state:"missing"} as const;
    throw error;
  }
}
export async function mutateOrganizationPlanAcceptanceGrant(partner:string,nomination:string,revoke:boolean){
  if(!isUuid(nomination))throw new Error("unavailable");
  const before=await readOrganizationPlanAcceptanceGrant(partner);
  if(before.nominationId!==nomination||before.state!==(revoke?"active":"missing"))throw new Error("stale grant");
  await pilotApiRequest<void>("/api/v1/admin/organizations/"+partner+"/manager-nominations/"+nomination+"/organization-plan-acceptance-grant"+(revoke?"/revoke":""),{method:revoke?"POST":"PUT"});
  const after=await readOrganizationPlanAcceptanceGrant(partner);
  if(after.nominationId!==nomination||after.state!==(revoke?"revoked":"active"))throw new Error("unconfirmed");
}
