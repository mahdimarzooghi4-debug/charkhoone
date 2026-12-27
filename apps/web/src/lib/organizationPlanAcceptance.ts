import type { organizationContext } from "@/app/partner/[kind]/organizationContext";
type Context=Awaited<ReturnType<typeof organizationContext>>;
const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const obj=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const text=(v:unknown,m:number):v is string=>typeof v==="string"&&v.length>0&&v.length<=m;
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<=64&&Number.isFinite(Date.parse(v));
const money=(v:unknown):v is string=>typeof v==="string"&&/^[1-9][0-9]{0,17}$/.test(v);
type Terms={annualRatePercent:string;minFinanceToman:string;maxFinanceToman:string;totalResourcesToman:string;startsOn:string;endsOn:string;grades:string[]};
type Acceptance={id:string;organizationShareBps:number;acceptedAtUtc:string;revokedAtUtc:string|null};
export type OrganizationPlanAcceptanceView={organizationId:string;organizationName:string;plan:{id:string;title:string;version:string;bankName:string;interestTerms:string;termMonths:number;canAccept:boolean;details:Terms|null};active:Acceptance|null;history:Acceptance[];hasMoreHistory:boolean};
export const organizationPlanAcceptanceEnabled=()=>process.env.CHARKHOONE_ORGANIZATION_PLAN_ACCEPTANCE_WEB_ENABLED==="true"&&process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true";
function base(context:Context){
 if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization)||!organizationPlanAcceptanceEnabled())return null;
 try{const b=new URL(context.base);if(b.username||b.password||b.pathname!=="/"||b.search||b.hash||(b.protocol!=="https:"&&!(context.allowPrivateApi&&b.origin==="http://api:8080")&&!(context.allowLocalHttp&&b.protocol==="http:"&&["localhost","127.0.0.1"].includes(b.hostname))))return null;return b}catch{return null}
}
function terms(v:unknown):Terms|null{
 if(!obj(v)||typeof v.annualRatePercent!=="string"||!/^\d{1,3}(?:\.\d{1,4})?$/.test(v.annualRatePercent)||Number(v.annualRatePercent)>100||
 !money(v.minFinanceToman)||!money(v.maxFinanceToman)||!money(v.totalResourcesToman)||BigInt(v.minFinanceToman)>BigInt(v.maxFinanceToman)||BigInt(v.maxFinanceToman)>BigInt(v.totalResourcesToman)||
 !date(v.startsOn)||!date(v.endsOn)||v.startsOn>v.endsOn||!Array.isArray(v.grades)||v.grades.length<1||v.grades.length>15||v.grades.some(x=>typeof x!=="string"||!(/^[A-E][1-3]$/).test(x))||new Set(v.grades).size!==v.grades.length)return null;
 return {annualRatePercent:v.annualRatePercent,minFinanceToman:v.minFinanceToman,maxFinanceToman:v.maxFinanceToman,totalResourcesToman:v.totalResourcesToman,startsOn:v.startsOn,endsOn:v.endsOn,grades:v.grades};
}
function acceptance(v:unknown,active:boolean):Acceptance|null{
 if(!obj(v)||!id(v.id)||typeof v.organizationShareBps!=="number"||!Number.isInteger(v.organizationShareBps)||v.organizationShareBps<0||v.organizationShareBps>10000||!date(v.acceptedAtUtc)||(active?v.revokedAtUtc!==null:(!date(v.revokedAtUtc)||Date.parse(v.revokedAtUtc)<Date.parse(v.acceptedAtUtc))))return null;
 return {id:v.id,organizationShareBps:v.organizationShareBps,acceptedAtUtc:v.acceptedAtUtc,revokedAtUtc:v.revokedAtUtc as string|null};
}
export function parseOrganizationPlanAcceptance(v:unknown,org:string,version:string):OrganizationPlanAcceptanceView|null{
 if(!obj(v)||v.organizationId!==org||!text(v.organizationName,120)||!obj(v.plan)||v.plan.id!==version||!text(v.plan.title,256)||!text(v.plan.version,64)||!text(v.plan.bankName,120)||!text(v.plan.interestTerms,10000)||typeof v.plan.termMonths!=="number"||!Number.isInteger(v.plan.termMonths)||v.plan.termMonths<1||v.plan.termMonths>120||typeof v.plan.canAccept!=="boolean"||!Array.isArray(v.history)||v.history.length>20||typeof v.hasMoreHistory!=="boolean")return null;
 const details=v.plan.details===null?null:terms(v.plan.details);if(v.plan.details!==null&&!details||v.plan.canAccept&&!details)return null;
 const active=v.active===null?null:acceptance(v.active,true);if(v.active!==null&&!active)return null;
 const history:Acceptance[]=[];const seen=new Set<string>(active?[active.id]:[]);
 for(const row of v.history){const a=acceptance(row,false);if(!a||seen.has(a.id))return null;seen.add(a.id);history.push(a);}
 return {organizationId:org,organizationName:v.organizationName,plan:{id:version,title:v.plan.title,version:v.plan.version,bankName:v.plan.bankName,interestTerms:v.plan.interestTerms,termMonths:v.plan.termMonths,canAccept:v.plan.canAccept,details},active,history,hasMoreHistory:v.hasMoreHistory};
}
const path=(o:string,v:string)=>"/api/v1/partners/organizations/"+o+"/plan-acceptance/"+v;
export async function requestOrganizationAcceptanceAccess(context:Context,org:string,fetcher:typeof fetch=fetch){
 const b=base(context);if(!b||!id(org))return false;
 try{return (await fetcher(new URL("/api/v1/partners/organizations/"+org+"/plan-acceptance-access",b),{headers:{authorization:context.authorization!},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)})).status===204;}catch{return false;}
}
export function parseOrganizationAcceptanceSummary(v:unknown,org:string,page:number,planIds:readonly string[]):Map<string,number|null>|null{
 if(!obj(v)||v.organizationId!==org.toLowerCase()||v.page!==page||v.pageSize!==25||
    typeof v.hasMore!=="boolean"||!Array.isArray(v.items)||v.items.length!==planIds.length||v.items.length>25||
    v.hasMore&&v.items.length!==25||new Set(planIds).size!==planIds.length)return null;
 const result=new Map<string,number|null>(),expected=new Set(planIds);
 for(const row of v.items){
  if(!obj(row)||!id(row.planVersionId)||!expected.has(row.planVersionId)||result.has(row.planVersionId)||
    !(row.organizationShareBps===null||typeof row.organizationShareBps==="number"&&Number.isInteger(row.organizationShareBps)&&row.organizationShareBps>=0&&row.organizationShareBps<=10000))return null;
  result.set(row.planVersionId,row.organizationShareBps);
 }
 return result;
}
export async function requestOrganizationAcceptanceSummary(context:Context,org:string,page:number,planIds:readonly string[],fetcher:typeof fetch=fetch){
 const b=base(context);if(!b||!id(org)||!Number.isSafeInteger(page)||page<1||page>10000||planIds.length>25||planIds.some(x=>!id(x)))return null;
 try{
  const r=await fetcher(new URL("/api/v1/partners/organizations/"+org+"/plan-acceptance-summary?page="+page,b),{headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  return r.ok?parseOrganizationAcceptanceSummary(await r.json(),org,page,planIds):null;
 }catch{return null;}
}
export async function requestOrganizationPlanAcceptance(context:Context,org:string,version:string,fetcher:typeof fetch=fetch){
 const b=base(context);if(!b||!id(org)||!id(version))return null;
 try{const r=await fetcher(new URL(path(org,version),b),{headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});return r.ok?parseOrganizationPlanAcceptance(await r.json(),org,version):null;}catch{return null;}
}
export type AcceptanceMutation={action:"accept";id:string;mode:"Organization"|"Shared"|"Tenant";organizationShareBps:number}|{action:"revoke";id:string};
const ascii=(v:string)=>v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660)).replace("٫",".");
export function parseOrganizationAcceptanceForm(form:FormData):AcceptanceMutation|null{
 const action=form.get("action"),key=form.get("id"),mode=form.get("mode");
 if(!id(key)||form.get("confirm")!=="true")return null;
 const keys=action==="accept"?(mode==="Shared"?["action","id","confirm","mode","percent"]:["action","id","confirm","mode"]):action==="revoke"?["action","id","confirm"]:[];
 if(!keys.length||keys.some(k=>!form.has(k))||[...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1))return null;
 if(action==="revoke")return {action,id:key};
 if(mode==="Organization"||mode==="Tenant")return {action:"accept",id:key,mode,organizationShareBps:mode==="Organization"?10000:0};
 if(mode==="Shared"&&typeof form.get("percent")==="string"){
  const s=ascii(String(form.get("percent")));if(!/^\d{1,2}(?:\.\d{1,2})?$/.test(s))return null;
  const [whole,fraction=""]=s.split(".");const bps=Number(whole)*100+Number(fraction.padEnd(2,"0"));
  if(bps>0&&bps<10000)return {action:"accept",id:key,mode,organizationShareBps:bps};
 }
 return null;
}
export async function mutateOrganizationPlanAcceptance(context:Context,org:string,version:string,m:AcceptanceMutation,fetcher:typeof fetch=fetch){
 const b=base(context);if(!b||!id(org)||!id(version)||!id(m.id))return false;
 const url=path(org,version)+(m.action==="revoke"?"/"+m.id+"/revoke":"");
 const body=m.action==="revoke"?{confirm:true}:{id:m.id,mode:m.mode,organizationShareBps:m.organizationShareBps,confirm:true};
 try{return (await fetcher(new URL(url,b),{method:"POST",headers:{authorization:context.authorization!,accept:"application/json","content-type":"application/json"},body:JSON.stringify(body),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)})).status===204;}catch{return false;}
}
