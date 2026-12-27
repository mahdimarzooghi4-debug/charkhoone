import {currentManager,isUuid,peopleWebEnabled} from "@/lib/adminPartnerPeople";
import {pilotApiRequest,PilotApiError} from "@/lib/pilotOperations";
export function bankPlanGrantWebEnabled():boolean{
  return peopleWebEnabled()&&process.env.CHARKHOONE_ADMIN_BANK_PLAN_GRANTS_ENABLED==="true";
}
export async function readBankPlanGrant(partner:string){
  if(!bankPlanGrantWebEnabled()||!isUuid(partner))throw new Error("unavailable");
  const manager=await currentManager("banks",partner);
  if(!manager||!isUuid(manager.id)||!isUuid(manager.userId)||manager.partnerId!==partner||manager.cancelledAtUtc!==null)throw new Error("unavailable");
  const path="/api/v1/admin/banks/"+partner+"/manager-nominations/"+manager.id+"/plan-authoring-grant";
  try{
    const value=await pilotApiRequest<unknown>(path);
    if(!value||typeof value!=="object"||Array.isArray(value))throw new Error("invalid grant");
    const v=value as Record<string,unknown>;
    if(v.nominationId!==manager.id||v.userId!==manager.userId||typeof v.authorizedAtUtc!=="string"||
      !Number.isFinite(Date.parse(v.authorizedAtUtc))||(v.revokedAtUtc!==null&&
      (typeof v.revokedAtUtc!=="string"||!Number.isFinite(Date.parse(v.revokedAtUtc)))))throw new Error("invalid grant");
    return {nominationId:manager.id,state:v.revokedAtUtc===null?"active":"revoked"} as const;
  }catch(error){
    if(error instanceof PilotApiError&&error.status===404)return {nominationId:manager.id,state:"missing"} as const;
    throw error;
  }
}
export async function mutateBankPlanGrant(partner:string,nomination:string,revoke:boolean){
  if(!isUuid(nomination))throw new Error("unavailable");
  const before=await readBankPlanGrant(partner);
  if(before.nominationId!==nomination||before.state!==(revoke?"active":"missing"))throw new Error("stale grant");
  await pilotApiRequest<void>("/api/v1/admin/banks/"+partner+"/manager-nominations/"+nomination+"/plan-authoring-grant"+(revoke?"/revoke":""),{method:revoke?"POST":"PUT"});
  const after=await readBankPlanGrant(partner);
  if(after.nominationId!==nomination||after.state!==(revoke?"revoked":"active"))throw new Error("unconfirmed");
}

export function bankBrokerageRelationshipWebEnabled():boolean{
 return bankPlanGrantWebEnabled()&&process.env.CHARKHOONE_ADMIN_BANK_PLAN_BROKERAGE_RELATIONSHIPS_ENABLED==="true";
}
export type BankBrokerageRelationship={relationshipId:string;brokerageId:string;name:string;brokerageActive:boolean};
export async function readBankBrokerageRelationships(partner:string):Promise<BankBrokerageRelationship[]>{
 if(!bankBrokerageRelationshipWebEnabled()||!isUuid(partner))throw new Error("unavailable");
 const data=await pilotApiRequest<unknown>("/api/v1/admin/banks/"+partner+"/brokerage-relationships");
 if(!Array.isArray(data)||data.length>500)throw new Error("invalid relationships");
 const seen=new Set<string>(),parties=new Set<string>(),out:BankBrokerageRelationship[]=[];
 for(const raw of data){
  if(!raw||typeof raw!=="object"||!isUuid(raw.relationshipId)||!isUuid(raw.brokerageId)||
    typeof raw.name!=="string"||!raw.name.trim()||raw.name.length>120||typeof raw.brokerageActive!=="boolean"||
    seen.has(raw.relationshipId.toLowerCase())||parties.has(raw.brokerageId.toLowerCase()))throw new Error("invalid relationship");
  seen.add(raw.relationshipId.toLowerCase());parties.add(raw.brokerageId.toLowerCase());
  out.push({relationshipId:raw.relationshipId,brokerageId:raw.brokerageId,name:raw.name,brokerageActive:raw.brokerageActive});
 }
 return out;
}
export async function mutateBankBrokerageRelationship(partner:string,relationship:string,brokerage:string,revoke:boolean){
 if(!isUuid(relationship)||!isUuid(brokerage))throw new Error("invalid relationship");
 const before=await readBankBrokerageRelationships(partner);
 const existing=before.find(r=>r.relationshipId===relationship);
 if(revoke?existing?.brokerageId!==brokerage:!!existing||before.some(r=>r.brokerageId===brokerage))throw new Error("stale relationship");
 const path="/api/v1/admin/banks/"+partner+"/brokerage-relationships/"+relationship;
 if(revoke)await pilotApiRequest<void>(path+"/revoke",{method:"POST"});
 else await pilotApiRequest<void>(path,{method:"PUT",headers:{"content-type":"application/json"},body:JSON.stringify({brokerageId:brokerage})});
 const after=await readBankBrokerageRelationships(partner);
 if(revoke?after.some(r=>r.relationshipId===relationship):!after.some(r=>r.relationshipId===relationship&&r.brokerageId===brokerage))
   throw new Error("unconfirmed");
}
