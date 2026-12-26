const isUuid = (value:unknown):value is string => typeof value==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)&&value!=="00000000-0000-0000-0000-000000000000";
export type BankOperationalCapability = "manual-review" | "funding-evidence";
export type BankOperationalGrant = {nominationId:string;userId:string;bankId:string;authorizedAtUtc:string;revokedAtUtc:string|null};

export function isBankOperationalCapability(value: unknown): value is BankOperationalCapability {
  return value === "manual-review" || value === "funding-evidence";
}
export const sameId=(value:unknown,expected:string)=>isUuid(value)&&value.toLowerCase()===expected.toLowerCase();
const validDate=(value:unknown):value is string=>typeof value==="string"&&value.length<=64&&Number.isFinite(Date.parse(value));
export function parseOperationalGrant(value:unknown,nomination:string,user:string,bankId:string):BankOperationalGrant|null {
  if(!value||typeof value!=="object"||Array.isArray(value)||!isUuid(nomination)||!isUuid(user)||!bankId.trim()) return null;
  const r=value as Record<string,unknown>;
  if(!sameId(r.nominationId,nomination)||!sameId(r.userId,user)||r.bankId!==bankId||!validDate(r.authorizedAtUtc)||!(r.revokedAtUtc===null||validDate(r.revokedAtUtc))) return null;
  return {nominationId:nomination,userId:user,bankId,authorizedAtUtc:r.authorizedAtUtc,revokedAtUtc:r.revokedAtUtc as string|null};
}

type PlanGrantPartner={id:string;bankId?:string|null};
type PlanGrantManager={id:string;partnerId:string;userId:string;cancelledAtUtc:string|null};
export function planGrantLinkScope(enabled:boolean,kind:string,partner:string,bank:PlanGrantPartner|undefined,manager:PlanGrantManager|undefined):boolean {
 return enabled&&kind==="banks"&&isUuid(partner)&&!!bank&&sameId(bank.id,partner)&&typeof bank.bankId==="string"&&!!bank.bankId.trim()&&
   !!manager&&sameId(manager.partnerId,partner)&&isUuid(manager.id)&&isUuid(manager.userId)&&manager.cancelledAtUtc===null;
}
export function planGrantDiscoveryLink(enabled:boolean,kind:string,partner:string,bank:PlanGrantPartner|undefined,manager:PlanGrantManager|undefined,grant:{nominationId:string}|undefined):string|null {
 return planGrantLinkScope(enabled,kind,partner,bank,manager)&&!!manager&&!!grant&&sameId(grant.nominationId,manager.id)
  ? "/admin/partners/bank-plan-authoring?partner="+encodeURIComponent(partner):null;
}
