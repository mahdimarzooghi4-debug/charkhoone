import type {BankReadContext} from "./bankReadSummary";

const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const obj=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const text=(v:unknown,max:number):v is string=>typeof v==="string"&&v.length>0&&v.length<=max&&v===v.trim()&&!/[\x00-\x1f\x7f-\x9f]/.test(v);
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<65&&Number.isFinite(Date.parse(v));
export const isBankPlanId=id;
export type BankPlanDraft={id:string;planId:string;version:string;sourceVersionId:string|null;title:string;interestTerms:string;createdAtUtc:string;publishedAtUtc:null};
export type BankPlanSource={id:string;title:string;interestTerms:string;version:string};
export type BankPlanAuthoringPage={partnerId:string;bankName:string;page:number;hasMoreDrafts:boolean;hasMoreSources:boolean;canPublish:boolean;termMonths:12;drafts:BankPlanDraft[];publishedPlans:BankPlanSource[]};

export function parseBankPlanAuthoring(v:unknown,partner:string,page:number):BankPlanAuthoringPage|null{
  if(!id(partner)||!obj(v)||v.partnerId!==partner||!text(v.bankName,256)||v.page!==page||v.termMonths!==12||
    typeof v.hasMoreDrafts!=="boolean"||typeof v.hasMoreSources!=="boolean"||typeof v.canPublish!=="boolean"||
    !Array.isArray(v.drafts)||v.drafts.length>20||!Array.isArray(v.publishedPlans)||v.publishedPlans.length>20||
    (v.hasMoreDrafts&&v.drafts.length!==20)||(v.hasMoreSources&&v.publishedPlans.length!==20))return null;
  const drafts:BankPlanDraft[]=[],publishedPlans:BankPlanSource[]=[];
  const seen=new Set<string>();
  for(const d of v.drafts){
    if(!obj(d)||!id(d.id)||!id(d.planId)||seen.has(d.id.toLowerCase())||!text(d.version,64)||
      (d.sourceVersionId!==null&&!id(d.sourceVersionId))||!text(d.title,120)||!text(d.interestTerms,500)||
      !date(d.createdAtUtc)||d.publishedAtUtc!==null)return null;
    seen.add(d.id.toLowerCase());
    drafts.push({id:d.id,planId:d.planId,version:d.version,sourceVersionId:d.sourceVersionId,title:d.title,
      interestTerms:d.interestTerms,createdAtUtc:d.createdAtUtc,publishedAtUtc:null});
  }
  for(const p of v.publishedPlans){
    if(!obj(p)||!id(p.id)||seen.has(p.id.toLowerCase())||!text(p.title,256)||!text(p.interestTerms,4000)||!text(p.version,64))return null;
    seen.add(p.id.toLowerCase());
    publishedPlans.push({id:p.id,title:p.title,interestTerms:p.interestTerms,version:p.version});
  }
  return {partnerId:partner,bankName:v.bankName,page,hasMoreDrafts:v.hasMoreDrafts,hasMoreSources:v.hasMoreSources,
    canPublish:v.canPublish,termMonths:12,drafts,publishedPlans};
}

export function bankPlanAuthoringWebEnabled():boolean{
  return process.env.CHARKHOONE_BANK_PLAN_AUTHORING_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true"
    &&process.env.CHARKHOONE_BANK_READ_WEB_ENABLED==="true";
}
function origin(context:BankReadContext):URL|null{
  if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/i.test(context.authorization))return null;
  try{
    const base=new URL(context.apiBaseUrl);if(base.username||base.password||base.pathname!=="/"||base.search||base.hash||
      (base.protocol!=="https:"&&!(context.allowInternalApiHttp===true&&base.origin==="http://api:8080")))return null;
    return base;
  }catch{return null;}
}
export async function readBankPlanAuthoring(context:BankReadContext,partner:string,page:number,fetcher:typeof fetch=fetch){
  const base=origin(context);
  if(!base||!id(partner)||!Number.isSafeInteger(page)||page<1||page>10000)return null;
  try{
    const result=await fetcher(new URL("/api/v1/partners/banks/"+partner+"/plan-authoring?page="+page,base),
      {headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
    return result.ok?parseBankPlanAuthoring(await result.json(),partner,page):null;
  }catch{return null;}
}
export type BankPlanMutation=
  |{action:"create";id:string;sourceVersionId:string|null;title:string;interestTerms:string}
  |{action:"edit";id:string;title:string;interestTerms:string;expectedTitle:string;expectedTerms:string}
  |{action:"publish";id:string;expectedTitle:string;expectedTerms:string;confirm:true};
export function parseBankPlanForm(form:FormData):BankPlanMutation|null{
  const action=form.get("action"),key=form.get("id"),title=form.get("title"),interestTerms=form.get("interestTerms");
  const expectedTitle=form.get("expectedTitle"),expectedTerms=form.get("expectedTerms"),source=form.get("sourceVersionId");
  if(!id(key)||typeof action!=="string")return null;
  const keys=action==="create"?["action","id","sourceVersionId","title","interestTerms"]:action==="edit"?
    ["action","id","title","interestTerms","expectedTitle","expectedTerms"]:action==="publish"?["action","id","expectedTitle","expectedTerms","confirm"]:[];
  if(keys.length===0||[...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1)||keys.some(k=>!form.has(k)))return null;
  if(action==="create"&&text(title,120)&&text(interestTerms,500)&&(source===""||id(source)))
    return {action,id:key,sourceVersionId:source===""?null:source,title,interestTerms};
  if(action==="edit"&&text(title,120)&&text(interestTerms,500)&&text(expectedTitle,120)&&text(expectedTerms,500))
    return {action,id:key,title,interestTerms,expectedTitle,expectedTerms};
  if(action==="publish"&&text(expectedTitle,120)&&text(expectedTerms,500)&&form.get("confirm")==="true")
    return {action,id:key,expectedTitle,expectedTerms,confirm:true};
  return null;
}
export async function mutateBankPlan(context:BankReadContext,partner:string,mutation:BankPlanMutation,fetcher:typeof fetch=fetch):Promise<boolean>{
  const base=origin(context);if(!base||!id(partner)||!id(mutation.id))return false;
  // Fixed paths, explicit fields: never forward caller-defined URL, token or body.
  const path="/api/v1/partners/banks/"+partner+"/plan-authoring/draft";
  let method:string,url:string,body:object;
  if(mutation.action==="create"){
    method="POST";url=path;body={id:mutation.id,sourceVersionId:mutation.sourceVersionId,title:mutation.title,interestTerms:mutation.interestTerms};
  }else if(mutation.action==="edit"){
    method="PUT";url=path+"/"+mutation.id;body={title:mutation.title,interestTerms:mutation.interestTerms,expectedTitle:mutation.expectedTitle,expectedTerms:mutation.expectedTerms};
  }else{
    method="POST";url=path+"/"+mutation.id+"/publish";body={expectedTitle:mutation.expectedTitle,expectedTerms:mutation.expectedTerms,confirm:mutation.confirm};
  }
  try{
    const response=await fetcher(new URL(url,base),{method,headers:{authorization:context.authorization!,accept:"application/json","content-type":"application/json"},
      body:JSON.stringify(body),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
    return response.status===204;
  }catch{return false;}
}
