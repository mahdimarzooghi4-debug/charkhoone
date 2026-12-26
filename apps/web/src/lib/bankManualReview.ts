import type {BankReadContext} from "./bankReadSummary";
export type ReviewItem={approvalId:string;applicationId:string;planTitle:string;grade:string;maximumEligibleLoanRial:string;revision:string;decisionRecorded:boolean;createdAtUtc:string};
export type ReviewPage={page:number;pageSize:number;hasMore:boolean;items:ReviewItem[]};
export const reviewId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const record=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const text=(v:unknown,max:number):v is string=>typeof v==="string"&&v.trim().length>0&&v.length<=max;
export function parseReviewPage(v:unknown,page:number):ReviewPage|null{
 if(!record(v)||v.page!==page||v.pageSize!==20||typeof v.hasMore!=="boolean"||!Array.isArray(v.items)||v.items.length>20)return null;
 const items:ReviewItem[]=[],seen=new Set<string>();
 for(const i of v.items){
  if(!record(i)||!reviewId(i.approvalId)||!reviewId(i.applicationId)||seen.has(i.approvalId)||
   !text(i.planTitle,256)||!text(i.grade,64)||typeof i.maximumEligibleLoanRial!=="string"||! /^[1-9][0-9]{0,15}$/.test(i.maximumEligibleLoanRial)||
   typeof i.revision!=="string"||!/^[a-f0-9]{64}$/.test(i.revision)||typeof i.decisionRecorded!=="boolean"||
   typeof i.createdAtUtc!=="string"||!Number.isFinite(Date.parse(i.createdAtUtc))) return null;
  seen.add(i.approvalId);
  items.push({approvalId:i.approvalId,applicationId:i.applicationId,planTitle:i.planTitle,grade:i.grade,
   maximumEligibleLoanRial:i.maximumEligibleLoanRial,revision:i.revision,decisionRecorded:i.decisionRecorded,createdAtUtc:i.createdAtUtc});
 }
 return {page,pageSize:20,hasMore:v.hasMore,items};
}
export function normalizeRial(v:string):string|null{
 const n=v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
 return /^[1-9][0-9]{0,15}$/.test(n)?n:null;
}
export async function reviewRequest(context:BankReadContext,partner:string,suffix:string,method:"GET"|"PUT",body?:unknown){
 if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/i.test(context.authorization)||!reviewId(partner))return null;
 try{
  const base=new URL(context.apiBaseUrl);if(base.username||base.password||base.pathname!=="/"||base.hash||base.search||
   (base.protocol!=="https:"&&!(context.allowInternalApiHttp===true&&base.origin==="http://api:8080")))return null;
  return await fetch(new URL("/api/v1/partners/banks/"+partner+"/manual-review"+suffix,base),{
   method,headers:{authorization:context.authorization,accept:"application/json",...(method==="PUT"?{"content-type":"application/json"}:{})},
   body:method==="PUT"?JSON.stringify(body):undefined,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
 }catch{return null;}
}
