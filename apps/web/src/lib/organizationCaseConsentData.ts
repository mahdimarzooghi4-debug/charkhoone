const obj=(v:unknown):v is Record<string,unknown>=>v!==null&&typeof v==="object"&&!Array.isArray(v);
export const caseId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const str=(v:unknown,n:number):v is string=>typeof v==="string"&&v.length>0&&v.length<=n;
const bps=(v:unknown):v is number=>typeof v==="number"&&Number.isInteger(v)&&v>=0&&v<=10000;
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<=64&&Number.isFinite(Date.parse(v));
const states=["AwaitingStructuredProcessing","PlanBound","ContractLinked","ClosedUnbound","Withdrawn"] as const;
export type OrganizationCaseState=typeof states[number];
const state=(v:unknown):v is OrganizationCaseState=>typeof v==="string"&&states.includes(v as OrganizationCaseState);
type OrganizationPlanTerms={annualRatePercent:string;minFinanceToman:string;maxFinanceToman:string;totalResourcesToman:string;startsOn:string;endsOn:string;grades:string[]};
const money=(v:unknown):v is string=>typeof v==="string"&&/^[1-9][0-9]{0,17}$/.test(v);
const day=(v:unknown):v is string=>typeof v==="string"&&/^\d{4}-\d{2}-\d{2}$/.test(v)&&Number.isFinite(Date.parse(v));
function parseOrganizationPlanTerms(v:unknown):OrganizationPlanTerms|null{
 if(!obj(v)||typeof v.annualRatePercent!=="string"||!/^\d{1,3}(?:\.\d{1,4})?$/.test(v.annualRatePercent)||Number(v.annualRatePercent)>100||
 !money(v.minFinanceToman)||!money(v.maxFinanceToman)||!money(v.totalResourcesToman)||BigInt(v.minFinanceToman)>BigInt(v.maxFinanceToman)||BigInt(v.maxFinanceToman)>BigInt(v.totalResourcesToman)||
 !day(v.startsOn)||!day(v.endsOn)||v.startsOn>v.endsOn||!Array.isArray(v.grades)||v.grades.length<1||v.grades.length>15||v.grades.some(x=>typeof x!=="string"||!(/^[A-E][1-3]$/).test(x))||new Set(v.grades).size!==v.grades.length)return null;
 return {annualRatePercent:v.annualRatePercent,minFinanceToman:v.minFinanceToman,maxFinanceToman:v.maxFinanceToman,totalResourcesToman:v.totalResourcesToman,startsOn:v.startsOn,endsOn:v.endsOn,grades:v.grades};
}
type PlanBase={title:string;version:string;bankName:string;organizationShareBps:number;tenantShareBps:number};
const validBase=(v:Record<string,unknown>)=>str(v.title,256)&&str(v.version,64)&&str(v.bankName,120)&&bps(v.organizationShareBps)&&bps(v.tenantShareBps)&&v.organizationShareBps+v.tenantShareBps===10000;
const base=(v:Record<string,unknown>):PlanBase=>({title:v.title as string,version:v.version as string,bankName:v.bankName as string,organizationShareBps:v.organizationShareBps as number,tenantShareBps:v.tenantShareBps as number});
export type CaseChoice=PlanBase&{acceptanceId:string;organizationId:string;planVersionId:string;organizationName:string;interestTerms:string;termMonths:number;details:OrganizationPlanTerms};
export type CustomerCaseConsent=PlanBase&{id:string;acceptanceId:string;organizationId:string;planVersionId:string;organizationName:string;consentedAtUtc:string;caseState:OrganizationCaseState;contractStatus:string|null;canWithdraw:boolean};
export type CustomerCaseView={applicationId:string;current:CustomerCaseConsent|null;choices:CaseChoice[]};
const contractStatus=(v:unknown,s:OrganizationCaseState):v is string|null=>v===null||(s==="ContractLinked"&&str(v,64));
function ownCase(x:unknown):CustomerCaseConsent|null{
 if(!obj(x)||!validBase(x)||!caseId(x.id)||!caseId(x.acceptanceId)||!caseId(x.organizationId)||!caseId(x.planVersionId)||!str(x.organizationName,120)||!date(x.consentedAtUtc)||!state(x.caseState)||!contractStatus(x.contractStatus,x.caseState)||typeof x.canWithdraw!=="boolean")return null;
 return {...base(x),id:x.id,acceptanceId:x.acceptanceId,organizationId:x.organizationId,planVersionId:x.planVersionId,organizationName:x.organizationName,consentedAtUtc:x.consentedAtUtc,caseState:x.caseState,contractStatus:x.contractStatus,canWithdraw:x.canWithdraw};
}
export function parseCustomerCaseConsent(v:unknown,applicationId:string):CustomerCaseView|null{
 if(!obj(v)||v.applicationId!==applicationId.toLowerCase()||!Array.isArray(v.choices)||v.choices.length>100)return null;
 const current=v.current===null?null:ownCase(v.current);if(v.current!==null&&!current||current&&v.choices.length)return null;
 const choices:CaseChoice[]=[],seen=new Set<string>();
 for(const x of v.choices){
  if(!obj(x)||!validBase(x)||!caseId(x.acceptanceId)||seen.has(x.acceptanceId)||!caseId(x.organizationId)||!caseId(x.planVersionId)||!str(x.organizationName,120)||!str(x.interestTerms,10000)||typeof x.termMonths!=="number"||!Number.isInteger(x.termMonths)||x.termMonths<1||x.termMonths>120)return null;
  const details=parseOrganizationPlanTerms(x.details);if(!details)return null;seen.add(x.acceptanceId);
  choices.push({...base(x),acceptanceId:x.acceptanceId,organizationId:x.organizationId,planVersionId:x.planVersionId,organizationName:x.organizationName,interestTerms:x.interestTerms,termMonths:x.termMonths,details});
 }
 return {applicationId:applicationId.toLowerCase(),current,choices};
}
export type OrganizationCaseItem=PlanBase&{id:string;firstName:string|null;lastName:string|null;consentedAtUtc:string;caseState:OrganizationCaseState;contractStatus:string|null};
export type OrganizationCases={organizationId:string;page:number;pageSize:number;hasMore:boolean;items:OrganizationCaseItem[]};
export function parseOrganizationCases(v:unknown,org:string,page:number,exportAll=false):OrganizationCases|null{
 const size=exportAll?10000:25;
 if(!obj(v)||v.organizationId!==org.toLowerCase()||v.page!==page||v.pageSize!==size||typeof v.hasMore!=="boolean"||!Array.isArray(v.items)||v.items.length>size||exportAll&&v.hasMore||v.hasMore&&v.items.length!==size)return null;
 const seen=new Set<string>(),items:OrganizationCaseItem[]=[];
 for(const x of v.items){
  if(!obj(x)||Object.keys(x).some(k=>!["id","firstName","lastName","title","version","bankName","organizationShareBps","tenantShareBps","consentedAtUtc","caseState","contractStatus"].includes(k))||!validBase(x)||!caseId(x.id)||seen.has(x.id)||!(x.firstName===null||str(x.firstName,80))||!(x.lastName===null||str(x.lastName,80))||!date(x.consentedAtUtc)||!state(x.caseState)||!contractStatus(x.contractStatus,x.caseState))return null;
  seen.add(x.id);items.push({...base(x),id:x.id,firstName:x.firstName,lastName:x.lastName,consentedAtUtc:x.consentedAtUtc,caseState:x.caseState,contractStatus:x.contractStatus});
 }
 return {organizationId:org.toLowerCase(),page,pageSize:size,hasMore:v.hasMore,items};
}
export function organizationCaseStateLabel(s:OrganizationCaseState){
 return ({AwaitingStructuredProcessing:"ثبت درخواست؛ در انتظار آماده‌سازی مسیر تأمین مالی",PlanBound:"طرح ثبت‌شده در پرونده",ContractLinked:"قرارداد مرتبط ثبت شده",ClosedUnbound:"مسیر سازمانی ادامه نیافته",Withdrawn:"درخواست سازمانی لغو شد"})[s];
}
export const shareLabel=(bps:number)=>(bps/100).toLocaleString("fa-IR",{maximumFractionDigits:2})+"٪";
