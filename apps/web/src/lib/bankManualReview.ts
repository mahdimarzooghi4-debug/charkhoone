import type {BankReadContext} from "./bankReadSummary";
// API independently verifies the signed bank reference and scoped manager grant.
export function manualReviewUiReady():boolean{return process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true";}
export function reviewDisplay(value:string):string{return value.replace(/[0-9]/g,c=>"۰۱۲۳۴۵۶۷۸۹"[Number(c)]);}
export function safeBankManagerName(authorization:string|null):string|null{
 const match=authorization?.match(/^Bearer [A-Za-z0-9_-]+\.([A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+$/i);
 if(!match||match[1].length>32768)return null;
 try{
  const c=JSON.parse(Buffer.from(match[1],"base64url").toString("utf8"));
  const clean=(v:unknown)=>typeof v==="string"&&v.length<=120&&/^[\p{L}\p{M}‌' -]+$/u.test(v)&&v.trim().length>0?v.trim():null;
  const first=clean(c?.given_name),last=clean(c?.family_name);
  return first&&last?first+" "+last:null;
 }catch{return null;}
}
export type ReviewItem={approvalId:string;planTitle:string;grade:string;maximumEligibleLoanRial:string;revision:string;bankReference:string;expiresAtUtc:string;decisionRecorded:boolean;createdAtUtc:string};
export type ReviewPage={page:number;pageSize:number;hasMore:boolean;items:ReviewItem[]};
export const reviewId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
export const validBankReference=(v:unknown):v is string=>typeof v==="string"&&/^CKMR-[a-f0-9]{32}$/.test(v);
const record=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const text=(v:unknown,max:number):v is string=>typeof v==="string"&&v.trim().length>0&&v.length<=max;
export function parseReviewPage(v:unknown,page:number):ReviewPage|null{
 if(!record(v)||v.page!==page||v.pageSize!==20||typeof v.hasMore!=="boolean"||!Array.isArray(v.items)||v.items.length>20)return null;
 const items:ReviewItem[]=[],seen=new Set<string>();
 for(const i of v.items){
  if(!record(i)||!reviewId(i.approvalId)||seen.has(i.approvalId)||
   !text(i.planTitle,256)||!text(i.grade,64)||typeof i.maximumEligibleLoanRial!=="string"||! /^[1-9][0-9]{0,15}$/.test(i.maximumEligibleLoanRial)||
   typeof i.revision!=="string"||!/^[a-f0-9]{64}$/.test(i.revision)||!validBankReference(i.bankReference)||typeof i.expiresAtUtc!=="string"||!Number.isFinite(Date.parse(i.expiresAtUtc))||typeof i.decisionRecorded!=="boolean"||
   typeof i.createdAtUtc!=="string"||!Number.isFinite(Date.parse(i.createdAtUtc))) return null;
  seen.add(i.approvalId);
  items.push({approvalId:i.approvalId,planTitle:i.planTitle,grade:i.grade,
   maximumEligibleLoanRial:i.maximumEligibleLoanRial,revision:i.revision,bankReference:i.bankReference,expiresAtUtc:i.expiresAtUtc,decisionRecorded:i.decisionRecorded,createdAtUtc:i.createdAtUtc});
 }
 return {page,pageSize:20,hasMore:v.hasMore,items};
}
// Portal accepts whole toman; the bank API remains canonical whole rial.
export function normalizeTomanToRial(v:string):string|null{
 const n=v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
 if(!(/^[1-9][0-9]{0,14}$/.test(n)||/^[1-9][0-9]{0,2}(?:[,٬][0-9]{3}){1,4}$/.test(n)))return null;
 return n.replace(/[,٬]/g,"")+"0";
}
export function reviewTomanDisplay(rial:string):string{
 const amount=BigInt(rial),toman=amount/10n,remainder=amount%10n;
 const digits=new Intl.NumberFormat("fa-IR");
 return digits.format(toman)+" تومان"+(remainder===0n?"":" و "+digits.format(remainder)+" ریال");
}
export async function reviewRequest(context:BankReadContext,partner:string,suffix:string,method:"GET"|"PUT"|"POST",body?:unknown){
 if(!manualReviewUiReady()||!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/i.test(context.authorization)||!reviewId(partner))return null;
 try{
  const base=new URL(context.apiBaseUrl);if(base.username||base.password||base.pathname!=="/"||base.hash||base.search||
   (base.protocol!=="https:"&&!(context.allowInternalApiHttp===true&&base.origin==="http://api:8080")))return null;
  return await fetch(new URL("/api/v1/partners/banks/"+partner+"/manual-review"+suffix,base),{
   method,headers:{authorization:context.authorization,accept:"application/json",...(method==="PUT"?{"content-type":"application/json"}:{})},
   body:method==="PUT"?JSON.stringify(body):undefined,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
 }catch{return null;}
}

export type ReviewReceipt={bankReference:string;decision:"Approved"|"Declined";approvedLoanRial:string|null;decidedAtUtc:string};
export function parseReviewReceipt(v:unknown):ReviewReceipt|null{
 if(!record(v)||!validBankReference(v.bankReference)||(v.decision!=="Approved"&&v.decision!=="Declined")||
  (v.decision==="Approved"?(typeof v.approvedLoanRial!=="string"||! /^[1-9][0-9]{0,15}$/.test(v.approvedLoanRial)):v.approvedLoanRial!==null)||
  typeof v.decidedAtUtc!=="string"||!Number.isFinite(Date.parse(v.decidedAtUtc)))return null;
 return {bankReference:v.bankReference,decision:v.decision,approvedLoanRial:v.approvedLoanRial as string|null,decidedAtUtc:v.decidedAtUtc};
}
export async function bankManualReviewAccess(context:BankReadContext,partner:string):Promise<boolean>{
 if(!manualReviewUiReady())return false;
 const r=await reviewRequest(context,partner,"?page=1&pageSize=20","GET");
 return !!r?.ok&&!!parseReviewPage(await r.json().catch(()=>null),1);
}

export type BankFundingPaymentCandidate={approvalId:string;requestId:string|null;brokerageId:string;brokerageName:string;amountRial:string;state:"ReadyToRequest"|"PaymentRequested"};
export function parseBankFundingPaymentCandidate(v:unknown,approvalId:string):BankFundingPaymentCandidate|null{
 if(!reviewId(approvalId)||!record(v)||Object.keys(v).some(k=>!["approvalId","requestId","brokerageId","brokerageName","amountRial","state"].includes(k))||
  v.approvalId!==approvalId.toLowerCase()||!reviewId(v.brokerageId)||!text(v.brokerageName,120)||/[\u0000-\u001f\u007f]/.test(v.brokerageName)||
  typeof v.amountRial!=="string"||!/^[1-9][0-9]{0,15}$/.test(v.amountRial)||!((v.state==="ReadyToRequest"&&v.requestId===null)||(v.state==="PaymentRequested"&&reviewId(v.requestId))))return null;
 return {approvalId:v.approvalId,requestId:v.requestId as string|null,brokerageId:v.brokerageId,brokerageName:v.brokerageName,amountRial:v.amountRial,state:v.state};
}
export async function bankFundingPaymentCandidate(context:BankReadContext,partner:string,approvalId:string,request=false):Promise<BankFundingPaymentCandidate|null>{
 if(!reviewId(approvalId))return null;
 const result=await reviewRequest(context,partner,"/"+approvalId.toLowerCase()+"/funding-payment-request",request?"POST":"GET");
 return result?.ok?parseBankFundingPaymentCandidate(await result.json().catch(()=>null),approvalId):null;
}
