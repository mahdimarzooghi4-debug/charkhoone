// Only server-supplied bank/plan/application aggregates; no preview fallback.
export type BankCount = { status: string; count: number };
export type BankPlanSummary = {
  planId: string; version: string; title: string; scope: "Public" | "Organizational";
  status: "Draft" | "Published" | "Suspended" | "Retired"; interestTerms: string; termMonths: number;
  applications: BankCount[];
};
export type BankReadPage = {
  partnerId:string; bankId:string; bankName:string; page:number; pageSize:number; hasMore:boolean; items:BankPlanSummary[];
};
const id = (v:unknown):v is string => typeof v==="string" && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v) && v!=="00000000-0000-0000-0000-000000000000";
const obj=(v:unknown):v is Record<string,unknown> => !!v && typeof v==="object" && !Array.isArray(v);
const txt=(v:unknown,max:number):v is string=>typeof v==="string" && v.trim().length>0 && v.length<=max;
const pageNum=(v:unknown):v is number=>typeof v==="number"&&Number.isSafeInteger(v)&&v>=1&&v<=10000;
export const applicationLabels:Record<string,string>={
  Draft:"پیش‌نویس",IdentityPending:"در انتظار احراز هویت",OrganizationCheckPending:"در انتظار بررسی سازمان",
  PlanSelectionPending:"در انتظار انتخاب طرح",PropertyContractPending:"در انتظار استعلام قرارداد",
  ExternalChecksPending:"در انتظار بررسی تکمیلی",ExternalCheckIndeterminate:"نتیجه بررسی نامشخص",
  NeedsDocuments:"نیازمند مدارک",DecisionReady:"آماده بررسی تصمیم",BankApprovalPending:"در انتظار تأیید بانک",
  FundingPending:"در انتظار تأمین مالی",ApprovedFunded:"تأمین مالی شده",Rejected:"رد شده",
  Withdrawn:"انصراف داده شده",Expired:"منقضی شده",
};
export const planLabels={Draft:"پیش‌نویس",Published:"منتشرشده",Suspended:"تعلیق‌شده",Retired:"بازنشسته"} as const;
function row(v:unknown):BankPlanSummary|null{
  if(!obj(v)||!id(v.planId)||!txt(v.version,64)||!txt(v.title,256)||!txt(v.interestTerms,4000)||
    (v.scope!=="Public"&&v.scope!=="Organizational")||typeof v.status!=="string"||!Object.hasOwn(planLabels,v.status)||
    (typeof v.termMonths!=="number"||!Number.isSafeInteger(v.termMonths)||v.termMonths<1||v.termMonths>120)||!Array.isArray(v.applications)||v.applications.length>Object.keys(applicationLabels).length)return null;
  const counts:BankCount[]=[],seen=new Set<string>();
  for(const c of v.applications){
    if(!obj(c)||typeof c.status!=="string"||!Object.hasOwn(applicationLabels,c.status)||seen.has(c.status)||
      typeof c.count!=="number"||!Number.isSafeInteger(c.count)||c.count<=0)return null;
    seen.add(c.status);counts.push({status:c.status,count:c.count});
  }
  return {planId:v.planId,version:v.version,title:v.title,scope:v.scope,status:v.status as BankPlanSummary["status"],
    interestTerms:v.interestTerms,termMonths:v.termMonths,applications:counts};
}
export function parseBankReadPage(v:unknown,partnerId:string,page:number):BankReadPage|null{
  if(!id(partnerId)||!pageNum(page)||!obj(v)||!id(v.partnerId)||v.partnerId.toLowerCase()!==partnerId.toLowerCase()||
    !txt(v.bankId,128)||!txt(v.bankName,256)||v.page!==page||v.pageSize!==20||typeof v.hasMore!=="boolean"||
    !Array.isArray(v.items)||v.items.length>20||(v.hasMore&&v.items.length!==20))return null;
  const items:BankPlanSummary[]=[],seen=new Set<string>();
  for(const item of v.items){const p=row(item);if(!p)return null;
    const key=JSON.stringify([p.planId.toLowerCase(),p.version]);if(seen.has(key))return null;
    seen.add(key);items.push(p);}
  return {partnerId:v.partnerId,bankId:v.bankId,bankName:v.bankName,page,pageSize:20,hasMore:v.hasMore,items};
}
export type BankReadContext={enabled:boolean;authorization:string|null;apiBaseUrl:string;allowLocalHttp:boolean;allowInternalApiHttp?:boolean};
export function bankReadAuthorization(incoming:Pick<Headers,"get">, ingressEnabled:boolean):string|null {
  if (!ingressEnabled) return incoming.get("authorization");
  const token=incoming.get("x-forwarded-access-token");
  return token&&/^[A-Za-z0-9._-]+$/.test(token)? "Bearer "+token:null;
}
async function requestPayload(context:BankReadContext,path:string,fetcher:typeof fetch):Promise<unknown|null>{
  if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/i.test(context.authorization))return null;
  try{
    const base=new URL(context.apiBaseUrl);
    const exactInternal=context.allowInternalApiHttp===true&&base.origin==="http://api:8080";
    if(base.username||base.password||base.pathname!=="/"||base.search||base.hash||
      (base.protocol!=="https:"&&!exactInternal&&!(context.allowLocalHttp&&base.protocol==="http:"&&["localhost","127.0.0.1"].includes(base.hostname))))return null;
    const response=await fetcher(new URL(path,base),{method:"GET",headers:{authorization:context.authorization,accept:"application/json"},
      cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
    return response.ok?await response.json():null;
  }catch{return null;}
}
export async function requestBankReadPage(context:BankReadContext,partnerId:string,page:number,fetcher:typeof fetch=fetch):Promise<BankReadPage|null>{
  if(!id(partnerId)||!pageNum(page))return null;
  return parseBankReadPage(await requestPayload(context,"/api/v1/partners/banks/"+partnerId+"/read-summary?page="+page+"&pageSize=20",fetcher),partnerId,page);
}
export type BankAccessibleEntry={partnerId:string;bankId:string;bankName:string};
export function parseAccessibleBanks(v:unknown):BankAccessibleEntry[]|null{
  if(!Array.isArray(v)||v.length>1)return null;
  const rows:BankAccessibleEntry[]=[];
  for(const b of v){if(!obj(b)||!id(b.partnerId)||!txt(b.bankId,128)||!txt(b.bankName,256))return null;
    rows.push({partnerId:b.partnerId,bankId:b.bankId,bankName:b.bankName});}
  return rows;
}
export async function requestAccessibleBanks(context:BankReadContext,fetcher:typeof fetch=fetch){
  return parseAccessibleBanks(await requestPayload(context,"/api/v1/partners/banks/accessible",fetcher));
}
const referenceStates=new Set(["BankApprovalPending","FundingPending","ApprovedFunded"]);
export type BankRequestReference={applicationId:string;planId:string;version:string;planTitle:string;status:string;createdAtUtc:string};
export type BankRequestPage=BankAccessibleEntry & {page:number;pageSize:number;hasMore:boolean;items:BankRequestReference[]};
export function parseBankRequestPage(v:unknown,partnerId:string,page:number):BankRequestPage|null{
  if(!id(partnerId)||!pageNum(page)||!obj(v)||!id(v.partnerId)||v.partnerId.toLowerCase()!==partnerId.toLowerCase()||
    !txt(v.bankId,128)||!txt(v.bankName,256)||v.page!==page||v.pageSize!==20||typeof v.hasMore!=="boolean"||
    !Array.isArray(v.items)||v.items.length>20||(v.hasMore&&v.items.length!==20))return null;
  const rows:BankRequestReference[]=[],seen=new Set<string>();
  for(const r of v.items){
    if(!obj(r)||!id(r.applicationId)||seen.has(r.applicationId.toLowerCase())||!id(r.planId)||!txt(r.version,64)||
      !txt(r.planTitle,256)||typeof r.status!=="string"||!referenceStates.has(r.status)||
      typeof r.createdAtUtc!=="string"||!Number.isFinite(Date.parse(r.createdAtUtc)))return null;
    seen.add(r.applicationId.toLowerCase());rows.push({applicationId:r.applicationId,planId:r.planId,
      version:r.version,planTitle:r.planTitle,status:r.status,createdAtUtc:r.createdAtUtc});
  }
  return {partnerId:v.partnerId,bankId:v.bankId,bankName:v.bankName,page,pageSize:20,hasMore:v.hasMore,items:rows};
}
export async function requestBankReferences(context:BankReadContext,partnerId:string,page:number,fetcher:typeof fetch=fetch):Promise<BankRequestPage|null>{
  if(!id(partnerId)||!pageNum(page))return null;
  return parseBankRequestPage(await requestPayload(context,"/api/v1/partners/banks/"+partnerId+"/request-references?page="+page+"&pageSize=20",fetcher),partnerId,page);
}

// Presentation only: callers must first receive a successful bank-scoped response
// for this same verified access token. Never use these display claims for access.
export function bankManagerDisplayName(authorization:string|null):string|null {
  const match=authorization?.match(/^Bearer [A-Za-z0-9_-]+\.([A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+$/i);
  if(!match||match[1].length>32768)return null;
  try{
    const claims=JSON.parse(Buffer.from(match[1],"base64url").toString("utf8"));
    if(!obj(claims))return null;
    const clean=(v:unknown):string|null=>{
      if(typeof v!=="string")return null;
      const s=v.trim().replace(/\s+/g," ");
      return s.length&&s.length<=120&&!/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/u.test(s)&&!/^\+?[0-9۰-۹٠-٩\s-]+$/u.test(s)?s:null;
    };
    const first=clean(claims.given_name),last=clean(claims.family_name);
    return first&&last? first+" "+last:clean(claims.name)??clean(claims.preferred_username);
  }catch{return null;}
}
