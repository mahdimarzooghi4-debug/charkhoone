
type Context={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
export type RosterItem={id:string;maskedNationalId:string;addedAtUtc:string};
export type RosterPage={organizationId:string;page:number;pageSize:25;hasMore:boolean;canAdd:boolean;items:RosterItem[]};
const isStaffNominationId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const object=(v:unknown):v is Record<string,unknown>=>typeof v==="object"&&v!==null&&!Array.isArray(v);
export const beneficiaryWebEnabled=()=>process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED==="true";
function baseContext(context:Context,id:string):URL|null{
 if(!beneficiaryWebEnabled()||!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization)||!isStaffNominationId(id))return null;
 try{const u=new URL(context.base);if(u.username||u.password||u.search||u.hash||u.pathname!=="/")return null;
 return u.protocol==="https:"||(context.allowPrivateApi&&u.origin==="http://api:8080")||(context.allowLocalHttp&&u.protocol==="http:"&&["localhost","127.0.0.1"].includes(u.hostname))?u:null;
 }catch{return null;}
}
export function normalizeNationalId(value:unknown):string|null{
 if(typeof value!=="string"||value.length>32)return null;
 const n=value.trim().replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
 if(!/^\d{10}$/.test(n)||/^(\d)\1{9}$/.test(n))return null;
 const rem=[...n.slice(0,9)].reduce((sum,c,i)=>sum+Number(c)*(10-i),0)%11;
 return Number(n[9])===(rem<2?rem:11-rem)?n:null;
}
export async function readBeneficiaryRoster(context:Context,id:string,page:number,fetcher:typeof fetch=fetch):Promise<RosterPage|null>{
 const base=baseContext(context,id);if(!base||!Number.isSafeInteger(page)||page<1||page>10000)return null;
 try{
  const r=await fetcher(new URL("/api/v1/partners/organizations/"+id+"/beneficiaries?page="+page,base),{headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  if(!r.ok)return null;const v:unknown=await r.json();
  if(!object(v)||v.organizationId!==id.toLowerCase()||v.page!==page||v.pageSize!==25||typeof v.hasMore!=="boolean"||typeof v.canAdd!=="boolean"||!Array.isArray(v.items)||v.items.length>25||(v.hasMore&&v.items.length!==25))return null;
  const items:RosterItem[]=[];const ids=new Set<string>();
  for(const x of v.items){if(!object(x)||!isStaffNominationId(x.id)||ids.has(x.id)||typeof x.maskedNationalId!=="string"||!/^••••••[0-9]{4}$/.test(x.maskedNationalId)||typeof x.addedAtUtc!=="string"||!Number.isFinite(Date.parse(x.addedAtUtc)))return null;ids.add(x.id);items.push({id:x.id,maskedNationalId:x.maskedNationalId,addedAtUtc:x.addedAtUtc});}
  return {organizationId:id,page,pageSize:25,hasMore:v.hasMore,canAdd:v.canAdd,items};
 }catch{return null;}
}
export type RosterMutation={action:"add";nationalId:string}|{action:"revoke";memberId:string};
export function parseBeneficiaryForm(form:FormData):RosterMutation|null{
 const action=form.get("action");if(action!=="add"&&action!=="revoke"||form.get("confirm")!=="true")return null;
 const keys=action==="add"?["action","nationalId","confirm"]:["action","memberId","confirm"];
 if([...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1)||keys.some(k=>!form.has(k)))return null;
 if(action==="add"){const nationalId=normalizeNationalId(form.get("nationalId"));return nationalId?{action,nationalId}:null;}
 const memberId=form.get("memberId");return isStaffNominationId(memberId)?{action,memberId}:null;
}
export async function mutateBeneficiaryRoster(context:Context,id:string,input:RosterMutation,fetcher:typeof fetch=fetch):Promise<boolean>{
 const base=baseContext(context,id);if(!base)return false;
 const prefix="/api/v1/partners/organizations/"+id+"/beneficiaries";
 const headers:Record<string,string>={authorization:context.authorization!,accept:"application/json"};
 let path=prefix,body:string|undefined;
 if(input.action==="add"){const national=normalizeNationalId(input.nationalId);if(!national)return false;headers["content-type"]="application/json";body=JSON.stringify({nationalId:national,confirm:true});}
 else{if(!isStaffNominationId(input.memberId))return false;path+="/"+input.memberId+"/revoke";}
 try{const r=await fetcher(new URL(path,base),{method:"POST",headers,body,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});return r.status===204;}catch{return false;}
}

export function parseBulkBeneficiaries(input:unknown):{ids:string[];invalidRows:number[];duplicateCount:number;tooMany:boolean}{
 if(typeof input!=="string"||input.length>24000)return {ids:[],invalidRows:[],duplicateCount:0,tooMany:true};
 const rows=input.replace(/^\uFEFF/,"").split(/\r?\n/);const ids:string[]=[],invalidRows:number[]=[];const seen=new Set<string>();let duplicateCount=0;let count=0;
 for(let i=0;i<rows.length;i++){
  const raw=rows[i].trim();if(!raw)continue;
  const value=raw.replace(/^"([^"]*)"$/,"$1").trim();
  if(i===0&&["کد ملی","کدملی","nationalId","national_id"].includes(value))continue;
  count++;if(count>500)return {ids:[],invalidRows:[],duplicateCount,tooMany:true};
  const id=normalizeNationalId(value);
  if(!id){invalidRows.push(i+1);continue;}
  if(seen.has(id)){duplicateCount++;continue;}
  seen.add(id);ids.push(id);
 }
 return {ids,invalidRows,duplicateCount,tooMany:false};
}
export async function bulkBeneficiaryRoster(context:Context,id:string,nationalIds:string[],fetcher:typeof fetch=fetch):Promise<{added:number;existing:number;duplicates:number}|null>{
 const base=baseContext(context,id);if(!base||nationalIds.length<1||nationalIds.length>500||nationalIds.some(x=>normalizeNationalId(x)!==x))return null;
 try{
  const path="/api/v1/partners/organizations/"+id+"/beneficiaries/bulk";
  const r=await fetcher(new URL(path,base),{method:"POST",headers:{authorization:context.authorization!,accept:"application/json","content-type":"application/json"},body:JSON.stringify({nationalIds,confirm:true}),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(30000)});
  if(!r.ok)return null;const p:unknown=await r.json();if(!object(p)||typeof p.added!=="number"||typeof p.existing!=="number"||typeof p.duplicates!=="number"||![p.added,p.existing,p.duplicates].every(n=>Number.isSafeInteger(n)&&n>=0)||p.added+p.existing+p.duplicates!==nationalIds.length)return null;
  return {added:p.added,existing:p.existing,duplicates:p.duplicates};
 }catch{return null;}
}
