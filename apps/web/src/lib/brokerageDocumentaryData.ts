const idPattern=/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
export const documentaryId=(x:unknown):x is string=>typeof x==="string"&&idPattern.test(x)&&x!=="00000000-0000-0000-0000-000000000000";
const date=(x:unknown):x is string=>typeof x==="string"&&Number.isFinite(Date.parse(x));
const amount=(x:unknown):x is string=>typeof x==="string"&&/^[0-9]{1,20}(\.[0-9]{1,4})?$/.test(x)&&/[1-9]/.test(x);
const text=(x:unknown,max:number):x is string=>typeof x==="string"&&x.length>0&&x.length<=max&&!/[\x00-\x1f\x7f]/.test(x);
const direction=(x:unknown):x is "receive"|"pay"=>x==="receive"||x==="pay";
export type DocumentaryGrant={id:string;issuerBankId:string;counterpartyBankId:string;issuerName:string;counterpartyName:string;direction:"receive"|"pay";maxAmountRial:string;authorizationReference:string;authorizedAtUtc:string;revokedAtUtc:string|null;available:boolean};
export type DocumentaryEvidence={id:string;direction:"receive"|"pay";issuerName:string;counterpartyName:string;bankReference:string;amountRial:string;paidAtUtc:string;status:"PendingReconciliation"};
export type DocumentaryPage={brokerageId:string;managerId?:string;page:number;hasMore:boolean;grants:DocumentaryGrant[];items:DocumentaryEvidence[]};
export function parseDocumentaryPage(v:unknown,brokerageId:string,page:number,managerId?:string):DocumentaryPage|null{
 if(!v||typeof v!=="object")return null;
 const x=v as Record<string,unknown>;
 if(x.brokerageId!==brokerageId||x.page!==page||typeof x.hasMore!=="boolean"||(managerId!==undefined?x.managerId!==managerId:x.managerId!==undefined))return null;
 if(!Array.isArray(x.grants)||x.grants.length>25||!Array.isArray(x.items)||x.items.length>25)return null;
 if(!x.grants.every(g=>g&&documentaryId(g.id)&&documentaryId(g.issuerBankId)&&documentaryId(g.counterpartyBankId)&&text(g.issuerName,120)&&text(g.counterpartyName,120)&&direction(g.direction)&&amount(g.maxAmountRial)&&text(g.authorizationReference,120)&&date(g.authorizedAtUtc)&&(g.revokedAtUtc===null||date(g.revokedAtUtc))&&typeof g.available==="boolean"&&(managerId!==undefined||g.available===true)))return null;
 if(!x.items.every(e=>e&&documentaryId(e.id)&&direction(e.direction)&&text(e.issuerName,120)&&text(e.counterpartyName,120)&&text(e.bankReference,120)&&amount(e.amountRial)&&date(e.paidAtUtc)&&e.status==="PendingReconciliation"))return null;
 const grants=(x.grants as DocumentaryGrant[]).map(g=>({id:g.id,issuerBankId:g.issuerBankId,counterpartyBankId:g.counterpartyBankId,issuerName:g.issuerName,counterpartyName:g.counterpartyName,direction:g.direction,maxAmountRial:g.maxAmountRial,authorizationReference:g.authorizationReference,authorizedAtUtc:g.authorizedAtUtc,revokedAtUtc:g.revokedAtUtc,available:g.available}));
 const items=(x.items as DocumentaryEvidence[]).map(e=>({id:e.id,direction:e.direction,issuerName:e.issuerName,counterpartyName:e.counterpartyName,bankReference:e.bankReference,amountRial:e.amountRial,paidAtUtc:e.paidAtUtc,status:e.status}));
 return {brokerageId,page,hasMore:x.hasMore,grants,items,...(managerId===undefined?{}:{managerId})};
}
export const documentaryDigits=(v:string)=>v.replace(/[۰-۹]/g,c=>String("۰۱۲۳۴۵۶۷۸۹".indexOf(c))).replace(/[٠-٩]/g,c=>String("٠١٢٣٤٥٦٧٨٩".indexOf(c)));
export const documentaryDisplay=(v:string)=>v.replace(/[0-9]/g,c=>"۰۱۲۳۴۵۶۷۸۹"[Number(c)]);
export const documentaryDate=(s:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(s));
export const documentaryDirection=(d:"receive"|"pay")=>d==="receive"?"دریافت":"پرداخت";
export const documentaryPage=(v:unknown)=>typeof v==="string"&&/^[1-9][0-9]{0,4}$/.test(v)&&Number(v)<=10000?Number(v):1;
