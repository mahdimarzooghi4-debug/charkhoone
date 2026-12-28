import {normalizeBeneficiaryName} from "./organizationBeneficiaryRoster";
import {isStaffNominationId as id} from "./partnerStaffNominations";
type Context={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
const obj=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const str=(v:unknown,max:number):v is string=>typeof v==="string"&&v.trim().length>0&&v.length<=max;
export const memberPlansEnabled=()=>process.env.CHARKHOONE_ORGANIZATION_MEMBER_PLANS_WEB_ENABLED==="true";
type Member={id:string;firstName:string|null;lastName:string|null};
type Plan={id:string;title:string;version:string;bankName:string;termMonths:number;interestTerms:string};
type Assignment={id:string;rosterId:string;planVersionId:string;organizationShareBps:number};
export type MemberPlans={organizationId:string;organizationName:string;members:Member[];plans:Plan[];assignments:Assignment[]};
const bps=(v:unknown):v is number=>typeof v==="number"&&Number.isSafeInteger(v)&&v>=0&&v<=10000;
export function parseMemberPlans(v:unknown,org:string):MemberPlans|null{
 if(!obj(v)||v.organizationId!==org||!str(v.organizationName,120)||!Array.isArray(v.members)||v.members.length>500||!Array.isArray(v.plans)||v.plans.length>500||!Array.isArray(v.assignments)||v.assignments.length>5000)return null;
 const members:Member[]=[],plans:Plan[]=[],assignments:Assignment[]=[],mids=new Set<string>(),pids=new Set<string>(),pairs=new Set<string>();
 for(const x of v.members){if(!obj(x)||!id(x.id)||mids.has(x.id)||!(x.firstName===null||normalizeBeneficiaryName(x.firstName))||!(x.lastName===null||normalizeBeneficiaryName(x.lastName)))return null;mids.add(x.id);members.push({id:x.id,firstName:x.firstName as string|null,lastName:x.lastName as string|null});}
 for(const x of v.plans){if(!obj(x)||!id(x.id)||pids.has(x.id)||!str(x.title,256)||!str(x.version,64)||!str(x.bankName,120)||!str(x.interestTerms,10000)||typeof x.termMonths!=="number"||!Number.isInteger(x.termMonths)||x.termMonths<1||x.termMonths>120)return null;pids.add(x.id);plans.push({id:x.id,title:x.title,version:x.version,bankName:x.bankName,termMonths:x.termMonths,interestTerms:x.interestTerms});}
 for(const x of v.assignments){if(!obj(x)||!id(x.id)||!id(x.rosterId)||!mids.has(x.rosterId)||!id(x.planVersionId)||!bps(x.organizationShareBps))return null;const key=x.rosterId+":"+x.planVersionId;if(pairs.has(key))return null;pairs.add(key);assignments.push({id:x.id,rosterId:x.rosterId,planVersionId:x.planVersionId,organizationShareBps:x.organizationShareBps});}
 return {organizationId:org,organizationName:v.organizationName,members,plans,assignments};
}
export function parseMemberAssignmentForm(form:FormData){
 const members=form.getAll("member"),plans=form.getAll("plan");
 if(form.get("confirm")!=="yes"||form.getAll("confirm").length!==1||!members.length||!plans.length||members.length*plans.length>100||!members.every(id)||!plans.every(id)||new Set(members).size!==members.length||new Set(plans).size!==plans.length)return null;
 const items:{rosterId:string;planVersionId:string;organizationShareBps:number}[]=[];
 for(const p of plans){const values=form.getAll("share_"+p);if(values.length!==1||typeof values[0]!=="string")return null;const v=values[0].replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace("٫",".");
 if(!/^\d{1,3}(?:\.\d{1,2})?$/.test(v)||Number(v)>100)return null;const share=Math.round(Number(v)*100);
 for(const member of members)items.push({rosterId:member,planVersionId:p,organizationShareBps:share});}
 if([...form.keys()].some(k=>!["member","plan","confirm",...plans.map(p=>"share_"+p)].includes(k)))return null;
 return items;
}
export async function memberPlanRequest(ctx:Context,org:string,action:"read"|"assign"|"revoke",payload?:unknown,revocation?:string){
 if(!memberPlansEnabled()||!ctx.enabled||!ctx.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(ctx.authorization)||!id(org)||action==="revoke"&&!id(revocation))return null;
 try{const base=new URL(ctx.base);if(base.username||base.password||base.search||base.hash||base.pathname!=="/"||!(base.protocol==="https:"||ctx.allowPrivateApi&&base.origin==="http://api:8080"||ctx.allowLocalHttp&&base.protocol==="http:"&&["localhost","127.0.0.1"].includes(base.hostname)))return null;
 const result=await fetch(new URL("/api/v1/partners/organizations/"+org+"/member-plans"+(action==="revoke"?"/"+revocation+"/revoke":""),base),{method:action==="read"?"GET":"POST",headers:{authorization:ctx.authorization,accept:"application/json",...(action==="assign"?{"content-type":"application/json"}:{})},...(action==="assign"?{body:JSON.stringify(payload)}:{}),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});
 return action==="read"&&result.ok?parseMemberPlans(await result.json(),org):action!=="read"&&result.status===204?true:null;
 }catch{return null;}
}
