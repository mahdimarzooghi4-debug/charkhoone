import type {BankReadContext} from "./bankReadSummary";

const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const obj=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const text=(v:unknown,max:number):v is string=>typeof v==="string"&&v.length>0&&v.length<=max&&v===v.trim()&&!/[\x00-\x1f\x7f-\x9f]/.test(v);
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<65&&Number.isFinite(Date.parse(v));
export const isBankPlanId=id;
export type BankPlanDraft={id:string;planId:string;version:string;sourceVersionId:string|null;title:string;interestTerms:string;createdAtUtc:string;publishedAtUtc:null;detailsJson:string|null;brokerageRelationshipId?:string;revenueAgreementId?:string};
export type BankPlanRevenueAgreement={id:string;contractReference:string;ratePercent:string;startsOn:string;endsOn:string|null};
export type BankPlanOrganization={id:string;name:string};
export type BankPlanBrokerage={relationshipId:string;brokerageId:string;name:string};
export type BankPlanDetails={scope:"Public"|"Organizational";termMonths:number;annualRatePercent:string;minFinanceToman:string;maxFinanceToman:string;totalResourcesToman:string;startsOn:string;endsOn:string;grades:string[];organizationIds:string[]};
export const BANK_PLAN_GRADES=[..."ABCDE"].flatMap(letter=>[1,2,3].map(n=>letter+n));
const amount=(v:unknown):v is string=>typeof v==="string"&&/^[1-9][0-9]{0,17}$/.test(v);
const rate=(v:unknown):v is string=>typeof v==="string"&&/^(?:0|[1-9][0-9]{0,2})(?:\.[0-9]{1,4})?$/.test(v)&&Number(v)<=100;
const iso=(v:unknown):v is string=>typeof v==="string"&&/^\d{4}-\d{2}-\d{2}$/.test(v)&&Number.isFinite(Date.parse(v))&&new Date(v).toISOString().slice(0,10)===v;
export function parseBankPlanDetails(raw:unknown):BankPlanDetails|null{
 if(typeof raw!=="string"||raw.length>8192)return null;
 try{const x:unknown=JSON.parse(raw);if(!obj(x)||Object.keys(x).length!==10||!(x.scope==="Public"||x.scope==="Organizational")||typeof x.termMonths!=="number"||!Number.isSafeInteger(x.termMonths)||x.termMonths<1||x.termMonths>120||
 !rate(x.annualRatePercent)||!amount(x.minFinanceToman)||!amount(x.maxFinanceToman)||!amount(x.totalResourcesToman)||BigInt(x.minFinanceToman)>BigInt(x.maxFinanceToman)||BigInt(x.maxFinanceToman)>BigInt(x.totalResourcesToman)||
 !iso(x.startsOn)||!iso(x.endsOn)||x.startsOn>x.endsOn||!Array.isArray(x.grades)||x.grades.length<1||x.grades.length>15||x.grades.some(g=>!BANK_PLAN_GRADES.includes(g))||new Set(x.grades).size!==x.grades.length||
 !Array.isArray(x.organizationIds)||x.organizationIds.length>100||x.organizationIds.some(v=>!id(v))||new Set(x.organizationIds).size!==x.organizationIds.length||(x.scope==="Public"?x.organizationIds.length!==0:x.organizationIds.length===0))return null;
 return x as unknown as BankPlanDetails;}catch{return null;}
}
export type BankPlanSource={id:string;title:string;interestTerms:string;version:string;detailsJson:string|null;brokerageRelationshipId?:string;revenueAgreementId?:string};
export type BankPlanAuthoringPage={partnerId:string;bankName:string;page:number;hasMoreDrafts:boolean;hasMoreSources:boolean;canPublish:boolean;canPublishStructured:boolean;termMonths:12;drafts:BankPlanDraft[];publishedPlans:BankPlanSource[];organizations:BankPlanOrganization[];brokerageBindingEnabled?:true;brokerages?:BankPlanBrokerage[];revenueAgreementBindingEnabled?:true;revenueAgreements?:BankPlanRevenueAgreement[]};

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
      !date(d.createdAtUtc)||d.publishedAtUtc!==null||(d.detailsJson!=null&&!parseBankPlanDetails(d.detailsJson))||(d.brokerageRelationshipId!=null&&!id(d.brokerageRelationshipId))||(d.revenueAgreementId!=null&&!id(d.revenueAgreementId)))return null;
    seen.add(d.id.toLowerCase());
    drafts.push({id:d.id,planId:d.planId,version:d.version,sourceVersionId:d.sourceVersionId,title:d.title,
      interestTerms:d.interestTerms,createdAtUtc:d.createdAtUtc,publishedAtUtc:null,detailsJson:typeof d.detailsJson==="string"?d.detailsJson:null,...(id(d.brokerageRelationshipId)?{brokerageRelationshipId:d.brokerageRelationshipId}:{}),...(id(d.revenueAgreementId)?{revenueAgreementId:d.revenueAgreementId}:{})});
  }
  for(const p of v.publishedPlans){
    if(!obj(p)||!id(p.id)||seen.has(p.id.toLowerCase())||!text(p.title,256)||!text(p.interestTerms,4000)||!text(p.version,64)||(p.detailsJson!=null&&!parseBankPlanDetails(p.detailsJson))||(p.brokerageRelationshipId!=null&&!id(p.brokerageRelationshipId))||(p.revenueAgreementId!=null&&!id(p.revenueAgreementId)))return null;
    seen.add(p.id.toLowerCase());
    publishedPlans.push({id:p.id,title:p.title,interestTerms:p.interestTerms,version:p.version,detailsJson:typeof p.detailsJson==="string"?p.detailsJson:null,...(id(p.brokerageRelationshipId)?{brokerageRelationshipId:p.brokerageRelationshipId}:{}),...(id(p.revenueAgreementId)?{revenueAgreementId:p.revenueAgreementId}:{})});
  }
  const organizations:BankPlanOrganization[]=[];
  if(v.organizations!==undefined){if(!Array.isArray(v.organizations)||v.organizations.length>500)return null;const orgs=new Set<string>();for(const o of v.organizations){if(!obj(o)||!id(o.id)||!text(o.name,120)||orgs.has(o.id.toLowerCase()))return null;orgs.add(o.id.toLowerCase());organizations.push({id:o.id,name:o.name});}}
  const brokerages:BankPlanBrokerage[]=[];
  if(v.brokerageBindingEnabled!==undefined&&typeof v.brokerageBindingEnabled!=="boolean")return null;
  if(v.brokerageBindingEnabled===true){
    if(!Array.isArray(v.brokerages)||v.brokerages.length>500)return null;
    const relationships=new Set<string>(),parties=new Set<string>();
    for(const b of v.brokerages){
      if(!obj(b)||!id(b.relationshipId)||!id(b.brokerageId)||!text(b.name,120)||relationships.has(b.relationshipId.toLowerCase())||parties.has(b.brokerageId.toLowerCase()))return null;
      relationships.add(b.relationshipId.toLowerCase());parties.add(b.brokerageId.toLowerCase());
      brokerages.push({relationshipId:b.relationshipId,brokerageId:b.brokerageId,name:b.name});
    }
  }else if(v.brokerages!==undefined&&(!Array.isArray(v.brokerages)||v.brokerages.length!==0))return null;
  const revenueAgreements:BankPlanRevenueAgreement[]=[],agreementIds=new Set<string>();
  if(v.revenueAgreementBindingEnabled!==undefined&&typeof v.revenueAgreementBindingEnabled!=="boolean")return null;
  if(v.revenueAgreementBindingEnabled===true){
    if(!Array.isArray(v.revenueAgreements)||v.revenueAgreements.length>500)return null;
    for(const a of v.revenueAgreements){
      if(!obj(a)||!id(a.id)||agreementIds.has(a.id.toLowerCase())||!text(a.contractReference,120)||!rate(a.ratePercent)||!iso(a.startsOn)||!(a.endsOn===null||iso(a.endsOn)&&a.endsOn>=a.startsOn))return null;
      agreementIds.add(a.id.toLowerCase());revenueAgreements.push({id:a.id,contractReference:a.contractReference,ratePercent:a.ratePercent,startsOn:a.startsOn,endsOn:a.endsOn});
    }
  }else if(v.revenueAgreements!==undefined&&(!Array.isArray(v.revenueAgreements)||v.revenueAgreements.length!==0))return null;
  return {partnerId:partner,bankName:v.bankName,page,hasMoreDrafts:v.hasMoreDrafts,hasMoreSources:v.hasMoreSources,
    canPublish:v.canPublish,canPublishStructured:v.canPublish===true&&v.canPublishStructured===true,termMonths:12,drafts,publishedPlans,organizations,
    ...(v.brokerageBindingEnabled===true?{brokerageBindingEnabled:true as const,brokerages}:{}),...(v.revenueAgreementBindingEnabled===true?{revenueAgreementBindingEnabled:true as const,revenueAgreements}:{})};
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
  |{action:"create";id:string;sourceVersionId:string|null;title:string;interestTerms:string;detailsJson?:string;brokerageRelationshipId?:string|null;revenueAgreementId?:string|null}
  |{action:"edit";id:string;title:string;interestTerms:string;expectedTitle:string;expectedTerms:string;detailsJson?:string;expectedDetailsJson?:string|null;brokerageRelationshipId?:string|null;revenueAgreementId?:string|null;expectedBrokerageRelationshipId?:string|null;expectedRevenueAgreementId?:string|null}
  |{action:"publish";id:string;expectedTitle:string;expectedTerms:string;confirm:true;expectedDetailsJson?:string;expectedBrokerageRelationshipId?:string|null;expectedRevenueAgreementId?:string|null};
const digits=(v:unknown)=>typeof v==="string"?v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660)).replace(/٬|,/g,"").replace(/٫/g,".").trim():"";
const structuredFields=["detailsVersion","scope","termMonths","annualRatePercent","minFinanceToman","maxFinanceToman","totalResourcesToman","startsOn","endsOn","grade","organizationId"];
function detailsFromForm(form:FormData):string|null{
 const normalizedMoney=(key:string)=>{const s=digits(form.get(key));return /^\d{1,18}$/.test(s)?BigInt(s).toString():"";};
 const rawRate=digits(form.get("annualRatePercent")),term=digits(form.get("termMonths"));
 if(!/^\d{1,3}(?:\.\d{1,4})?$/.test(rawRate)||!/^\d{1,3}$/.test(term))return null;
 const x={scope:form.get("scope"),termMonths:Number(term),annualRatePercent:String(Number(rawRate)),minFinanceToman:normalizedMoney("minFinanceToman"),maxFinanceToman:normalizedMoney("maxFinanceToman"),totalResourcesToman:normalizedMoney("totalResourcesToman"),startsOn:form.get("startsOn"),endsOn:form.get("endsOn"),grades:form.getAll("grade").sort(),organizationIds:form.getAll("organizationId").sort()};
 const serialized=JSON.stringify(x);return parseBankPlanDetails(serialized)?serialized:null;
}
export function parseBankPlanForm(form:FormData):BankPlanMutation|null{
  const action=form.get("action"),key=form.get("id"),title=form.get("title");let interestTerms=form.get("interestTerms");
  const expectedTitle=form.get("expectedTitle"),expectedTerms=form.get("expectedTerms"),source=form.get("sourceVersionId");
  if(!id(key)||typeof action!=="string")return null;
  const keys=action==="create"?["action","id","sourceVersionId","title","interestTerms"]:action==="edit"?
    ["action","id","title","interestTerms","expectedTitle","expectedTerms"]:action==="publish"?["action","id","expectedTitle","expectedTerms","confirm"]:[];
  const structured=form.get("detailsVersion")==="1"&&(action==="create"||action==="edit");
  const structuredPublish=action==="publish"&&form.has("expectedDetailsJson");if(structuredPublish)keys.push("expectedDetailsJson");
  if(structured){keys.push(...structuredFields);if(action==="edit")keys.push("expectedDetailsJson");}
  const hasBrokerage=(action==="create"||action==="edit")&&form.has("brokerageRelationshipId");
  const hasExpectedBrokerage=(action==="edit"||action==="publish")&&form.has("expectedBrokerageRelationshipId");
  if(action==="edit"&&hasBrokerage!==hasExpectedBrokerage)return null;
  if(hasBrokerage)keys.push("brokerageRelationshipId");
  if(hasExpectedBrokerage)keys.push("expectedBrokerageRelationshipId");
  const brokerage=form.get("brokerageRelationshipId"),expectedBrokerage=form.get("expectedBrokerageRelationshipId");
  if(hasBrokerage&&brokerage!==""&&!id(brokerage)||hasExpectedBrokerage&&expectedBrokerage!==""&&!id(expectedBrokerage))return null;
  const brokeragePart=hasBrokerage?{brokerageRelationshipId:id(brokerage)?brokerage:null}:{};
  const expectedBrokeragePart=hasExpectedBrokerage?{expectedBrokerageRelationshipId:id(expectedBrokerage)?expectedBrokerage:null}:{};
  const hasRevenue=(action==="create"||action==="edit")&&form.has("revenueAgreementId");
  const hasExpectedRevenue=(action==="edit"||action==="publish")&&form.has("expectedRevenueAgreementId");
  if(action==="edit"&&hasRevenue!==hasExpectedRevenue)return null;
  if(hasRevenue)keys.push("revenueAgreementId");
  if(hasExpectedRevenue)keys.push("expectedRevenueAgreementId");
  const revenue=form.get("revenueAgreementId"),expectedRevenue=form.get("expectedRevenueAgreementId");
  if(hasRevenue&&revenue!==""&&!id(revenue)||hasExpectedRevenue&&expectedRevenue!==""&&!id(expectedRevenue))return null;
  const revenuePart=hasRevenue?{revenueAgreementId:id(revenue)?revenue:null}:{};
  const expectedRevenuePart=hasExpectedRevenue?{expectedRevenueAgreementId:id(expectedRevenue)?expectedRevenue:null}:{};
  const multi=structured?["grade","organizationId"]:[];
  if(keys.length===0||[...form.keys()].some(k=>!keys.includes(k)||(!multi.includes(k)&&form.getAll(k).length!==1))||keys.some(k=>!multi.includes(k)&&!form.has(k)))return null;
  const detailsJson=structured?detailsFromForm(form):null;
  if(structured&&!detailsJson)return null;
  if(structured&&interestTerms===""){
    const d=parseBankPlanDetails(detailsJson);
    if(!d)return null;
    const fa=(v:string)=>v.replace(/[0-9]/g,x=>"۰۱۲۳۴۵۶۷۸۹"[Number(x)]).replace(".","٫");
    const amount=(v:string)=>BigInt(v).toLocaleString("fa-IR")+" تومان";
    interestTerms=`طرح ${d.scope==="Organizational"?"اختصاصی سازمان":"عمومی"}، مدت ${fa(String(d.termMonths))} ماه، سود سالانه بانک ${fa(d.annualRatePercent)}٪، تأمین مالی از ${amount(d.minFinanceToman)} تا ${amount(d.maxFinanceToman)}، سقف منابع ${amount(d.totalResourcesToman)}؛ رتبه‌های مجاز: ${d.grades.join("، ")}.`;
  }

  const expectedDetailsJson=(structured&&action==="edit"||structuredPublish)?form.get("expectedDetailsJson"):null;
  if(expectedDetailsJson!==null&&expectedDetailsJson!==""&&!parseBankPlanDetails(expectedDetailsJson))return null;
  if(action==="create"&&text(title,120)&&text(interestTerms,500)&&(source===""||id(source)))
    return {action,id:key,sourceVersionId:source===""?null:source,title,interestTerms,...(detailsJson?{detailsJson}:{}),...brokeragePart,...revenuePart};
  if(action==="edit"&&text(title,120)&&text(interestTerms,500)&&text(expectedTitle,120)&&text(expectedTerms,500))
    return {action,id:key,title,interestTerms,expectedTitle,expectedTerms,...(detailsJson?{detailsJson,expectedDetailsJson:typeof expectedDetailsJson==="string"&&expectedDetailsJson!==""?expectedDetailsJson:null}:{}),...brokeragePart,...expectedBrokeragePart,...revenuePart,...expectedRevenuePart};
  if(action==="publish"&&text(expectedTitle,120)&&text(expectedTerms,500)&&form.get("confirm")==="true")
    return {action,id:key,expectedTitle,expectedTerms,confirm:true,...(structuredPublish&&typeof expectedDetailsJson==="string"&&expectedDetailsJson?{expectedDetailsJson}:{}),...expectedBrokeragePart,...expectedRevenuePart};
  return null;
}
export async function mutateBankPlan(context:BankReadContext,partner:string,mutation:BankPlanMutation,fetcher:typeof fetch=fetch):Promise<boolean>{
  const base=origin(context);if(!base||!id(partner)||!id(mutation.id))return false;
  // Fixed paths, explicit fields: never forward caller-defined URL, token or body.
  const path="/api/v1/partners/banks/"+partner+"/plan-authoring/draft";
  let method:string,url:string,body:object;
  if(mutation.action==="create"){
    method="POST";url=path;body={id:mutation.id,sourceVersionId:mutation.sourceVersionId,title:mutation.title,interestTerms:mutation.interestTerms,...(mutation.detailsJson?{detailsJson:mutation.detailsJson}:{}),...(mutation.brokerageRelationshipId!==undefined?{brokerageRelationshipId:mutation.brokerageRelationshipId}:{}),...(mutation.revenueAgreementId!==undefined?{revenueAgreementId:mutation.revenueAgreementId}:{})};
  }else if(mutation.action==="edit"){
    method="PUT";url=path+"/"+mutation.id;body={title:mutation.title,interestTerms:mutation.interestTerms,expectedTitle:mutation.expectedTitle,expectedTerms:mutation.expectedTerms,...(mutation.detailsJson?{detailsJson:mutation.detailsJson,expectedDetailsJson:mutation.expectedDetailsJson??null}:{}),...(mutation.brokerageRelationshipId!==undefined?{brokerageRelationshipId:mutation.brokerageRelationshipId}:{}),...(mutation.revenueAgreementId!==undefined?{revenueAgreementId:mutation.revenueAgreementId}:{}),...(mutation.expectedBrokerageRelationshipId!==undefined?{expectedBrokerageRelationshipId:mutation.expectedBrokerageRelationshipId}:{}),...(mutation.expectedRevenueAgreementId!==undefined?{expectedRevenueAgreementId:mutation.expectedRevenueAgreementId}:{})};
  }else{
    method="POST";url=path+"/"+mutation.id+"/publish";body={expectedTitle:mutation.expectedTitle,expectedTerms:mutation.expectedTerms,confirm:mutation.confirm,...(mutation.expectedDetailsJson?{expectedDetailsJson:mutation.expectedDetailsJson}:{}),...(mutation.expectedBrokerageRelationshipId!==undefined?{expectedBrokerageRelationshipId:mutation.expectedBrokerageRelationshipId}:{}),...(mutation.expectedRevenueAgreementId!==undefined?{expectedRevenueAgreementId:mutation.expectedRevenueAgreementId}:{})};
  }
  try{
    const response=await fetcher(new URL(url,base),{method,headers:{authorization:context.authorization!,accept:"application/json","content-type":"application/json"},
      body:JSON.stringify(body),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
    return response.status===204;
  }catch{return false;}
}
