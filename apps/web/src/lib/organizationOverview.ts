const isStaffNominationId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
type Context = { enabled:boolean; authorization:string|null; base:string; allowLocalHttp:boolean; allowPrivateApi?:boolean };
type Plan = {id:string;bankName:string;title:string;version:string;termMonths:number;interestTerms:string};
type Overview = {organization:{id:string;name:string;partnerCode:number};plans:{items:Plan[];page:number;pageSize:25;hasMore:boolean};casesAvailable:false};
const object=(v:unknown):v is Record<string,unknown>=>typeof v==="object"&&v!==null&&!Array.isArray(v);
const label=(v:unknown,n:number):v is string=>typeof v==="string"&&v.length>0&&v.length<=n;
export async function requestOrganizationOverview(context:Context,id:string,page:number,fetcher:typeof fetch=fetch):Promise<Overview|null>{
  if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/i.test(context.authorization)||!isStaffNominationId(id)||!Number.isSafeInteger(page)||page<1||page>10000)return null;
  try {
    const base=new URL(context.base);
    if(base.username||base.password||base.pathname!=="/"||base.search||base.hash||
       (base.protocol!=="https:"&&!(context.allowPrivateApi&&base.origin==="http://api:8080")&&!(context.allowLocalHttp&&base.protocol==="http:"&&["localhost","127.0.0.1"].includes(base.hostname))))return null;
    const response=await fetcher(new URL("/api/v1/partners/organizations/"+id+"/overview?page="+page,base),
      {headers:{authorization:context.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
    if(!response.ok)return null;
    const v:unknown=await response.json();
    if(!object(v)||v.casesAvailable!==false||!object(v.organization)||v.organization.id!==id.toLowerCase()||
      !label(v.organization.name,120)||typeof v.organization.partnerCode!=="number"||!Number.isInteger(v.organization.partnerCode)||
      v.organization.partnerCode<3000001||v.organization.partnerCode>3999999||!object(v.plans)||v.plans.page!==page||
      v.plans.pageSize!==25||typeof v.plans.hasMore!=="boolean"||!Array.isArray(v.plans.items)||v.plans.items.length>25)return null;
    const items:Plan[]=[];const seen=new Set<string>();
    for(const p of v.plans.items){
      if(!object(p)||!isStaffNominationId(p.id)||seen.has(p.id)||!label(p.bankName,120)||!label(p.title,256)||
         !label(p.version,64)||(typeof p.termMonths!=="number"||!Number.isSafeInteger(p.termMonths)||p.termMonths<1||p.termMonths>120)||!label(p.interestTerms,10000))return null;
      seen.add(p.id);items.push({id:p.id,bankName:p.bankName,title:p.title,version:p.version,termMonths:p.termMonths,interestTerms:p.interestTerms});
    }
    return {organization:{id:v.organization.id,name:v.organization.name,partnerCode:v.organization.partnerCode},plans:{items,page,pageSize:25,hasMore:v.plans.hasMore},casesAvailable:false};
  }catch{return null;}
}

export async function requestAccessibleOrganizations(context:Context,fetcher:typeof fetch=fetch){
 if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization))return null;
 try{const base=new URL(context.base);if(base.username||base.password||base.pathname!=="/"||base.search||base.hash||(base.protocol!=="https:"&&!(context.allowPrivateApi&&base.origin==="http://api:8080")&&!(context.allowLocalHttp&&base.protocol==="http:"&&["localhost","127.0.0.1"].includes(base.hostname))))return null;
 const r=await fetcher(new URL("/api/v1/partners/organizations/accessible",base),{headers:{authorization:context.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});if(!r.ok)return null;const rows:unknown=await r.json();if(!Array.isArray(rows)||rows.length>1)return null;
 const result:{id:string;name:string;partnerCode:number}[]=[];for(const row of rows){if(!object(row)||!isStaffNominationId(row.id)||!label(row.name,120)||typeof row.partnerCode!=="number"||!Number.isInteger(row.partnerCode)||row.partnerCode<3000001||row.partnerCode>3999999)return null;result.push({id:row.id,name:row.name,partnerCode:row.partnerCode})}return result;}catch{return null;}
}
