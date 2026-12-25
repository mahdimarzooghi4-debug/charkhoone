import { pilotApiRequest, isAdminPreviewMode } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
export type BrokeragePerson = {userId:string;name:string|null;role:string|null;isActive:boolean};
export type BrokeragePeople = {partner:{id:string;name:string;isActive:boolean;partnerCode?:number};items:BrokeragePerson[];page:number;pageSize:number;hasMore:boolean;activationUserId:string|null;activationState:string|null};
export type BrokerageAction = "prepare-manager"|"preclear"|"authorize"|"revoke"|"suspend"|"agreement-grant"|"agreement-revoke";
export function brokeragePeopleEnabled() { return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_BROKERAGE_PEOPLE_ENABLED === "true"; }
export function brokerageAgreementGrantEnabled(){return brokeragePeopleEnabled()&&process.env.CHARKHOONE_ADMIN_BROKERAGE_AGREEMENT_GRANTS_ENABLED==="true";}
export async function readBrokerageAgreementGrant(id:string,user:string){
 if(!brokerageAgreementGrantEnabled()||!isUuid(user))throw new Error("Unavailable");
 const value=await pilotApiRequest<unknown>(base(id)+`/managers/${user}/agreement-read-grant`);
 if(!value||typeof value!=="object")throw new Error("Invalid response");
 const r=value as Record<string,unknown>;
 if(r.brokerageId!==id||r.userId!==user||typeof r.authorizedAtUtc!=="string"||!Number.isFinite(Date.parse(r.authorizedAtUtc))||(r.revokedAtUtc!==null&&(typeof r.revokedAtUtc!=="string"||!Number.isFinite(Date.parse(r.revokedAtUtc)))))throw new Error("Invalid response");
 return {authorizedAtUtc:r.authorizedAtUtc,revokedAtUtc:r.revokedAtUtc as string|null};
}
function base(id:string) { if (!brokeragePeopleEnabled() || !isUuid(id)) throw new Error("Unavailable"); return `/api/v1/admin/brokerages/${id}`; }
export function readBrokeragePeople(id:string,page:number) { return pilotApiRequest<BrokeragePeople>(base(id)+`/people?page=${page}&pageSize=25`); }
export function readManagerPreflight(id:string,user:string,check:"account-state"|"role-state") {
  if (!isUuid(user)) throw new Error("Invalid target");
  return pilotApiRequest<{accountState?:string;roleState?:string}>(base(id)+`/initial-manager/${user}/${check}`);
}
export function brokerageAction(id:string,action:BrokerageAction,user?:string) {
  const prefix=base(id);
  if (action==="suspend") return pilotApiRequest<void>(prefix+"/suspend",{method:"POST"});
  if (!isUuid(user)) throw new Error("Invalid target");
  switch(action) {
    case "prepare-manager": return pilotApiRequest(prefix+`/initial-manager/${user}`,{method:"PUT"});
    case "preclear": return pilotApiRequest(prefix+`/eligible-staff/${user}`,{method:"PUT"});
    case "authorize": return pilotApiRequest(prefix+`/initial-manager/${user}/authorize-activation`,{method:"POST"});
    case "agreement-grant": case "agreement-revoke":
      if(!brokerageAgreementGrantEnabled())throw new Error("Unavailable");
      return pilotApiRequest<void>(prefix+`/managers/${user}/agreement-read-grant`+(action==="agreement-revoke"?"/revoke":""),{method:action==="agreement-revoke"?"POST":"PUT"});
    case "revoke": return pilotApiRequest(prefix+`/managers/${user}/revoke`,{method:"POST"});
    default: throw new Error("Invalid action");
  }
}
