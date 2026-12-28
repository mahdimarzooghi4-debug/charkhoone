const structuredCollectionId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const structuredMonth=(v:unknown):number|null=>typeof v==="string"&&/^(?:[1-9]|1[0-2])$/.test(v)?Number(v):null;
export const payoutPurposes=["BankRemittance","OwnerPayout"] as const;
export type PayoutPurpose=typeof payoutPurposes[number];
export type PayoutRow={contractMonthNumber:number;purpose:PayoutPurpose;dueAtUtc:string;amountRial:string;requestId:string|null;paidRial:string;confirmedAtUtc:string|null;canRequest:boolean;bankSharePending?:boolean;bankShare?:{agreementReference:string;ratePercent:string;grossRial:string;shareRial:string;netRial:string}|null};
export type PayoutSchedule={scopeId:string;items:PayoutRow[]};
const obj=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const money=(v:unknown):v is string=>typeof v==="string"&&/^(?:0|[1-9][0-9]{0,27})$/.test(v);
const timestamp=(v:unknown):v is string=>typeof v==="string"&&v.length<=40&&/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/u.test(v)&&Number.isFinite(Date.parse(v));
export const payoutPurpose=(v:unknown):v is PayoutPurpose=>v==="BankRemittance"||v==="OwnerPayout";
export function parsePayoutSchedule(v:unknown,contractId:string):PayoutSchedule|null{
 if(!structuredCollectionId(contractId)||!obj(v)||Object.keys(v).some(k=>k!=="scopeId"&&k!=="items")||
 !structuredCollectionId(v.scopeId)||v.scopeId.toLowerCase()!==contractId.toLowerCase()||!Array.isArray(v.items)||v.items.length!==24)return null;
 const items:PayoutRow[]=[],seen=new Set<string>();
 for(const [index,row] of v.items.entries()){
  const month=Math.floor(index/2)+1,purpose=payoutPurposes[index%2];
  if(!obj(row)||Object.keys(row).some(k=>!["contractMonthNumber","purpose","dueAtUtc","amountRial","requestId","paidRial","confirmedAtUtc","canRequest","bankSharePending","bankShare"].includes(k))||
   row.contractMonthNumber!==month||row.purpose!==purpose||!timestamp(row.dueAtUtc)||!money(row.amountRial)||!money(row.paidRial)||
   !(row.requestId===null||structuredCollectionId(row.requestId))||!(row.confirmedAtUtc===null||timestamp(row.confirmedAtUtc))||typeof row.canRequest!=="boolean")return null;
  const amount=BigInt(row.amountRial),paid=BigInt(row.paidRial);
  if(row.requestId){const id=row.requestId.toLowerCase();if(seen.has(id))return null;seen.add(id);}
  if(amount===0n){if(paid!==0n||row.requestId!==null||row.confirmedAtUtc!==null||row.canRequest)return null;}
  else if(paid===amount){if(!row.requestId||!row.confirmedAtUtc||row.canRequest)return null;}
  else if(paid!==0n||row.confirmedAtUtc!==null||(row.canRequest&&row.requestId!==null))return null;
  const bankSharePending=row.bankSharePending===true;
  if(row.bankSharePending!==undefined&&typeof row.bankSharePending!=="boolean"||bankSharePending&&(purpose!=="BankRemittance"||row.canRequest))return null;
  let bankShare:PayoutRow["bankShare"]=null;
  if(row.bankShare!=null){
    const q=row.bankShare;
    if(purpose!=="BankRemittance"||!obj(q)||typeof q.agreementReference!=="string"||q.agreementReference.length<1||q.agreementReference.length>120||typeof q.ratePercent!=="string"||!/^\d{1,3}(?:\.\d{1,4})?$/.test(q.ratePercent)||Number(q.ratePercent)>100||!money(q.shareRial)||!money(q.netRial)||!money(q.grossRial)||BigInt(q.shareRial)+BigInt(q.netRial)!==BigInt(q.grossRial)||BigInt(q.netRial)!==amount)return null;
    bankShare={agreementReference:q.agreementReference,ratePercent:q.ratePercent,grossRial:q.grossRial,shareRial:q.shareRial,netRial:q.netRial};
  }
  items.push({contractMonthNumber:month,purpose,dueAtUtc:row.dueAtUtc,amountRial:row.amountRial,paidRial:row.paidRial,requestId:row.requestId?.toLowerCase()??null,confirmedAtUtc:row.confirmedAtUtc,canRequest:row.canRequest,...(bankSharePending||bankShare?{bankSharePending,bankShare}:{})});
 }
 return {scopeId:contractId.toLowerCase(),items};
}
export function structuredPayoutPath(contractId:string,month:number|null,purpose:PayoutPurpose|null){
 if(!structuredCollectionId(contractId)||(month===null?purpose!==null:structuredMonth(String(month))!==month||!payoutPurpose(purpose)))return null;
 return "/api/v1/admin/contracts/"+contractId.toLowerCase()+"/structured-payouts"+(month===null?"":"/"+month+"/"+purpose+"/request");
}
export function adminStructuredPayoutAllowed(target:URL,init:RequestInit){
 if(target.search||target.hash||init.body!=null||process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED!=="true")return false;
 const match=/^\/api\/v1\/admin\/contracts\/([0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})\/structured-payouts(?:\/([1-9]|1[0-2])\/(BankRemittance|OwnerPayout)\/request)?$/.exec(target.pathname);
 return !!match&&structuredCollectionId(match[1])&&(init.method??"GET").toUpperCase()===(match[2]?"POST":"GET");
}
export function parsePayoutForm(form:FormData){
 const keys=["contractId","month","purpose","confirm"];
 if(keys.some(k=>form.getAll(k).length!==1)||[...form.keys()].some(k=>!keys.includes(k))||form.get("confirm")!=="yes")return null;
 const contractId=form.get("contractId"),month=structuredMonth(form.get("month")),purpose=form.get("purpose");
 return structuredCollectionId(contractId)&&month!==null&&payoutPurpose(purpose)?{contractId:contractId.toLowerCase(),month,purpose}:null;
}
export function payoutStatus(row:PayoutRow){
 if(row.bankSharePending)return "در انتظار آماده‌سازی پرداخت خالص بانک";
 if(row.amountRial==="0")return "تعهد پرداخت ندارد";
 if(row.confirmedAtUtc)return "پرداخت تأییدشده";
 if(row.requestId)return "درخواست ثبت‌شده؛ در انتظار پرداخت";
 if(row.canRequest)return "آماده ثبت درخواست پرداخت";
 return "در انتظار فراهم شدن شرایط پرداخت";
}
