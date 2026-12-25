export type BankAdminCapability = "summary" | "request-references";
export type BankAdminGrantAction = "bank-summary-grant" | "bank-summary-revoke" | "bank-requests-grant" | "bank-requests-revoke";
export type BankAdminGrant = {nominationId:string; userId:string; bankId:string; capability:BankAdminCapability; authorizedAtUtc:string; revokedAtUtc:string|null};
const actions: Record<BankAdminGrantAction,{capability:BankAdminCapability; segment:string; revoke:boolean}> = {
  "bank-summary-grant": {capability:"summary",segment:"read-summary-grant",revoke:false},
  "bank-summary-revoke": {capability:"summary",segment:"read-summary-grant",revoke:true},
  "bank-requests-grant": {capability:"request-references",segment:"request-reference-grant",revoke:false},
  "bank-requests-revoke": {capability:"request-references",segment:"request-reference-grant",revoke:true},
};
export function bankGrantOperation(action:string) {
  return Object.prototype.hasOwnProperty.call(actions,action) ? actions[action as BankAdminGrantAction] : null;
}
export function bankGrantSegment(capability:BankAdminCapability) {
  return capability==="summary"?"read-summary-grant":"request-reference-grant";
}
const exactId=(x:unknown,y:string):boolean=>typeof x==="string"&&x.toLowerCase()===y.toLowerCase();
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<65&&Number.isFinite(Date.parse(v));
export function parseBankAdminGrant(value:unknown,capability:BankAdminCapability,nominationId:string,userId:string):BankAdminGrant|null {
  if(!value||typeof value!=="object"||Array.isArray(value))return null;
  const r=value as Record<string,unknown>;
  if(!exactId(r.nominationId,nominationId)||!exactId(r.userId,userId)||r.capability!==capability||
    typeof r.bankId!=="string"||!r.bankId.trim()||r.bankId.length>200||!date(r.authorizedAtUtc)||
    (r.revokedAtUtc!==null&&!date(r.revokedAtUtc)))return null;
  return {nominationId:nominationId,userId:userId,capability,bankId:r.bankId,authorizedAtUtc:r.authorizedAtUtc,revokedAtUtc:r.revokedAtUtc};
}
