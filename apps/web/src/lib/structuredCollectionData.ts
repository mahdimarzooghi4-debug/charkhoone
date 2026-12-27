export type StructuredCollectionRow={
  contractMonthNumber:number;dueAtUtc:string;amountRial:string;requestId:string|null;paidRial:string;
  confirmedAtUtc:string|null;canRequest:boolean;
};
export type StructuredCollectionSchedule={scopeId:string;items:StructuredCollectionRow[]};
export const structuredCollectionId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const object=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const money=(v:unknown):v is string=>typeof v==="string"&&/^(?:0|[1-9][0-9]{0,27})$/.test(v);
const timestamp=(v:unknown):v is string=>typeof v==="string"&&v.length<=40&&/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/u.test(v)&&Number.isFinite(Date.parse(v));
export function structuredMonth(value:unknown):number|null{
  return typeof value==="string"&&/^(?:[1-9]|1[0-2])$/.test(value)?Number(value):null;
}
export function parseStructuredCollections(raw:unknown,scopeId:string):StructuredCollectionSchedule|null{
  if(!structuredCollectionId(scopeId)||!object(raw)||!structuredCollectionId(raw.scopeId)||raw.scopeId.toLowerCase()!==scopeId.toLowerCase()||
    Object.keys(raw).some(k=>!["scopeId","items"].includes(k))||!Array.isArray(raw.items)||raw.items.length!==12)return null;
  const items:StructuredCollectionRow[]=[],seenRequests=new Set<string>();
  let priorPaid=true,lastDue=-Infinity,requestable=false;
  for(const [index,value] of raw.items.entries()){
    if(!object(value)||Object.keys(value).some(k=>!["contractMonthNumber","dueAtUtc","amountRial","requestId","paidRial","confirmedAtUtc","canRequest"].includes(k))||
      value.contractMonthNumber!==index+1||!timestamp(value.dueAtUtc)||!money(value.amountRial)||!money(value.paidRial)||
      !(value.requestId===null||structuredCollectionId(value.requestId))||!(value.confirmedAtUtc===null||timestamp(value.confirmedAtUtc))||
      typeof value.canRequest!=="boolean")return null;
    const due=Date.parse(value.dueAtUtc),amount=BigInt(value.amountRial),paid=BigInt(value.paidRial);
    if(due<=lastDue)return null;lastDue=due;
    if(value.requestId!==null){
      const id=value.requestId.toLowerCase();if(seenRequests.has(id))return null;seenRequests.add(id);
    }
    if(amount===0n){
      if(paid!==0n||value.requestId!==null||value.confirmedAtUtc!==null||value.canRequest)return null;
    }else{
      if(paid!==0n&&paid!==amount)return null;
      if(paid===amount){
        if(!value.requestId||!value.confirmedAtUtc||value.canRequest)return null;
      }else if(value.confirmedAtUtc!==null)return null;
      if(value.canRequest){
        if(!priorPaid||requestable||value.requestId!==null||paid!==0n)return null;
        requestable=true;
      }
      if(paid!==amount)priorPaid=false;
    }
    items.push({contractMonthNumber:index+1,dueAtUtc:value.dueAtUtc,amountRial:value.amountRial,
      requestId:value.requestId?.toLowerCase()??null,paidRial:value.paidRial,confirmedAtUtc:value.confirmedAtUtc,canRequest:value.canRequest});
  }
  return {scopeId:scopeId.toLowerCase(),items};
}
export function structuredCollectionPath(scope:"tenant"|"organization",scopeId:string,partnerId:string|null,month:number|null){
  if(!structuredCollectionId(scopeId)||(scope==="organization"?!structuredCollectionId(partnerId):partnerId!==null)||
    (month!==null&&structuredMonth(String(month))!==month))return null;
  const root=scope==="tenant"?"/api/v1/contracts/"+scopeId.toLowerCase():
    "/api/v1/partners/organizations/"+partnerId!.toLowerCase()+"/cases/"+scopeId.toLowerCase();
  return root+"/structured-collections"+(month===null?"":"/"+month+"/request");
}
export function parseStructuredRequestForm(data:FormData,tenant:boolean):{scopeId:string|null;month:number}|null{
  const keys=tenant?["contractId","month","confirm"]:["month","confirm"];
  if(keys.some(k=>data.getAll(k).length!==1)||[...data.keys()].some(k=>!keys.includes(k))||data.get("confirm")!=="yes")return null;
  const month=structuredMonth(data.get("month")),scopeId=data.get("contractId");
  if(month===null||tenant&&!structuredCollectionId(scopeId))return null;
  return {scopeId:tenant?(scopeId as string).toLowerCase():null,month};
}
export function structuredCollectionStatus(row:StructuredCollectionRow):string{
  if(row.amountRial==="0")return "سهم پرداخت ندارد";
  if(row.confirmedAtUtc)return "پرداخت تأییدشده";
  if(row.requestId)return "درخواست ثبت‌شده؛ در انتظار پرداخت";
  if(row.canRequest)return "آماده ثبت درخواست پرداخت";
  return "در انتظار فراهم شدن شرایط پرداخت";
}
