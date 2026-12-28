import {caseId,parseOrganizationCases,type OrganizationCases} from "./organizationCaseConsentData";
type Context={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
export async function requestOrganizationCases(context:Context,org:string,page:number,exportAll=false,fetcher:typeof fetch=fetch,memberId?:string):Promise<OrganizationCases|null>{
 if(!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization)||!caseId(org)||memberId!==undefined&&!caseId(memberId)||!Number.isSafeInteger(page)||page<1||page>10000||exportAll&&page!==1)return null;
 try{
  const base=new URL(context.base);
  if(base.username||base.password||base.pathname!=="/"||base.search||base.hash||(base.protocol!=="https:"&&!(context.allowPrivateApi&&base.origin==="http://api:8080")&&!(context.allowLocalHttp&&base.protocol==="http:"&&["localhost","127.0.0.1"].includes(base.hostname))))return null;
  const q=new URLSearchParams(exportAll?{}:{page:String(page)});if(memberId)q.set("memberId",memberId);
  const r=await fetcher(new URL("/api/v1/partners/organizations/"+org+"/cases"+(exportAll?"/export":"")+(q.size?"?"+q.toString():""),base),{headers:{authorization:context.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(exportAll?30000:8000)});
  return r.ok?parseOrganizationCases(await r.json(),org,page,exportAll,memberId):null;
 }catch{return null;}
}
