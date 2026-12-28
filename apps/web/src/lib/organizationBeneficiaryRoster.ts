
type Context={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
export type AccountLinkStatus="NeedsCompletion"|"Unavailable"|"Linked"|"Pending";
export type RosterItem={accountLinkStatus?:AccountLinkStatus;id:string;maskedNationalId:string;firstName?:string|null;lastName?:string|null;maskedMobile?:string|null;addedAtUtc:string};
export type RosterPage={organizationId:string;page:number;pageSize:25;hasMore:boolean;canAdd:boolean;items:RosterItem[]};
const isStaffNominationId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const validLinkStatus=(v:unknown):v is AccountLinkStatus=>typeof v==="string"&&["NeedsCompletion","Unavailable","Linked","Pending"].includes(v);
export const accountLinkStatusLabel=(status:AccountLinkStatus|undefined)=>status==="Linked"?"ارتباط تأییدشده":status==="Pending"?"در انتظار تأیید فرد":status==="NeedsCompletion"?"اطلاعات نیازمند تکمیل":"در دسترس نیست";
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
export function normalizeBeneficiaryMobile(value:unknown):string|null{
 if(typeof value!=="string"||value.length>24)return null;
 const n=value.trim().replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660)).replace(/^\+98|^0098/,"0");
 return /^09[0-9]{9}$/.test(n)?n:null;
}
export async function readBeneficiaryRoster(context:Context,id:string,page:number,fetcher:typeof fetch=fetch):Promise<RosterPage|null>{
 const base=baseContext(context,id);if(!base||!Number.isSafeInteger(page)||page<1||page>10000)return null;
 try{
  const r=await fetcher(new URL("/api/v1/partners/organizations/"+id+"/beneficiaries?page="+page,base),{headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  if(!r.ok)return null;const v:unknown=await r.json();
  if(!object(v)||v.organizationId!==id.toLowerCase()||v.page!==page||v.pageSize!==25||typeof v.hasMore!=="boolean"||typeof v.canAdd!=="boolean"||!Array.isArray(v.items)||v.items.length>25||(v.hasMore&&v.items.length!==25))return null;
  const items:RosterItem[]=[];const ids=new Set<string>();
  for(const x of v.items){if(!object(x)||!isStaffNominationId(x.id)||ids.has(x.id)||typeof x.maskedNationalId!=="string"||!/^••••••[0-9]{4}$/.test(x.maskedNationalId)||typeof x.addedAtUtc!=="string"||!Number.isFinite(Date.parse(x.addedAtUtc)))return null;ids.add(x.id);const firstName=normalizeBeneficiaryName(x.firstName),lastName=normalizeBeneficiaryName(x.lastName);if((x.firstName!=null&&!firstName)||(x.lastName!=null&&!lastName)||Boolean(firstName)!==Boolean(lastName))return null;if(x.maskedMobile!=null&&(typeof x.maskedMobile!=="string"||!/^•••••••[0-9]{4}$/.test(x.maskedMobile)))return null;if(x.accountLinkStatus!==undefined&&(!validLinkStatus(x.accountLinkStatus)||x.accountLinkStatus==="Linked"&&!x.maskedMobile))return null;items.push({id:x.id,...(validLinkStatus(x.accountLinkStatus)?{accountLinkStatus:x.accountLinkStatus}:{}),maskedNationalId:x.maskedNationalId,maskedMobile:typeof x.maskedMobile==="string"?x.maskedMobile:null,addedAtUtc:x.addedAtUtc,...(firstName&&lastName?{firstName,lastName}:{})});}
  return {organizationId:id,page,pageSize:25,hasMore:v.hasMore,canAdd:v.canAdd,items};
 }catch{return null;}
}
type NamedFields={nationalId:string;firstName:string;lastName:string;mobile:string};
export type RosterMutation=({action:"add"}&NamedFields)|({action:"complete";memberId:string}&NamedFields)|{action:"revoke";memberId:string};
export function parseBeneficiaryForm(form:FormData):RosterMutation|null{
 const action=form.get("action");if(action!=="add"&&action!=="complete"&&action!=="revoke"||form.get("confirm")!=="true")return null;
 const keys=action==="revoke"?["action","memberId","confirm"]:["action","nationalId","confirm","firstName","lastName","mobile",...(action==="complete"?["memberId"]:[])];
 if([...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1)||keys.some(k=>!form.has(k)))return null;
 if(action==="add"||action==="complete"){const nationalId=normalizeNationalId(form.get("nationalId"));if(!nationalId)return null;
 const firstName=normalizeBeneficiaryName(form.get("firstName")),lastName=normalizeBeneficiaryName(form.get("lastName")),mobile=normalizeBeneficiaryMobile(form.get("mobile"));if(!firstName||!lastName||!mobile)return null;
 if(action==="complete"){const memberId=form.get("memberId");return isStaffNominationId(memberId)?{action,memberId,nationalId,firstName,lastName,mobile}:null;}return {action,nationalId,firstName,lastName,mobile};}
 const memberId=form.get("memberId");return isStaffNominationId(memberId)?{action,memberId}:null;
}
export async function mutateBeneficiaryRoster(context:Context,id:string,input:RosterMutation,fetcher:typeof fetch=fetch,employee=false):Promise<boolean>{
 const base=baseContext(context,id);if(!base)return false;
 if(employee&&input.action!=="add")return false;
 const prefix="/api/v1/partners/organizations/"+id+(employee?"/employee-beneficiaries":"/beneficiaries");
 const headers:Record<string,string>={authorization:context.authorization!,accept:"application/json"};
 let path=prefix,body:string|undefined;
 if(input.action==="add"||input.action==="complete"){if(input.action==="complete"){if(!isStaffNominationId(input.memberId))return false;path+="/"+input.memberId+"/complete";}const national=normalizeNationalId(input.nationalId);if(!national||!normalizeBeneficiaryName(input.firstName)||!normalizeBeneficiaryName(input.lastName)||normalizeBeneficiaryMobile(input.mobile)!==input.mobile)return false;headers["content-type"]="application/json";body=JSON.stringify({nationalId:national,firstName:input.firstName,lastName:input.lastName,mobile:input.mobile,confirm:true});}
 else{if(!isStaffNominationId(input.memberId))return false;path+="/"+input.memberId+"/revoke";}
 try{const r=await fetcher(new URL(path,base),{method:"POST",headers,body,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});return r.status===204;}catch{return false;}
}

export function normalizeBeneficiaryName(value:unknown):string|null{
 if(typeof value!=="string"||value.length>80)return null;
 const n=value.trim().normalize("NFC");
 return /^\p{L}[\p{L}\p{M} .‌\u200d'’\-]*$/u.test(n)?n:null;
}
export type BulkBeneficiary={firstName:string;lastName:string;nationalId:string;mobile:string};
export function parseBulkBeneficiaries(input:unknown):{members:BulkBeneficiary[];invalidRows:number[];duplicateCount:number;tooMany:boolean}{
 if(typeof input!=="string"||input.length>100000)return {members:[],invalidRows:[],duplicateCount:0,tooMany:true};
 const rows=input.replace(/^\uFEFF/,"").split(/\r?\n/);const members:BulkBeneficiary[]=[],invalidRows:number[]=[];const seen=new Map<string,BulkBeneficiary>();let duplicateCount=0;let count=0;
 for(let i=0;i<rows.length;i++){
  const raw=rows[i].trim();if(!raw)continue;
  const cols=raw.split(raw.includes("\t")?"\t":raw.includes(";")?";":",").map(v=>v.trim().replace(/^"([^"]*)"$/,"$1").trim());
  if(i===0&&cols.length===4&&["نام","firstName"].includes(cols[0])&&["نام خانوادگی","lastName"].includes(cols[1])&&["کد ملی","کدملی","nationalId"].includes(cols[2])&&["موبایل","شماره موبایل","mobile"].includes(cols[3]))continue;
  count++;if(count>500)return {members:[],invalidRows:[],duplicateCount,tooMany:true};
  const firstName=normalizeBeneficiaryName(cols[0]),lastName=normalizeBeneficiaryName(cols[1]),nationalId=normalizeNationalId(cols[2]),mobile=normalizeBeneficiaryMobile(cols[3]);
  if(cols.length!==4||!firstName||!lastName||!nationalId||!mobile){invalidRows.push(i+1);continue;}
  const prior=seen.get(nationalId);
  if(prior){if(prior.firstName!==firstName||prior.lastName!==lastName||prior.mobile!==mobile)invalidRows.push(i+1);else duplicateCount++;continue;}
  const member={firstName,lastName,nationalId,mobile};seen.set(nationalId,member);members.push(member);
 }
 return {members,invalidRows,duplicateCount,tooMany:false};
}
export async function bulkBeneficiaryRoster(context:Context,id:string,members:BulkBeneficiary[],fetcher:typeof fetch=fetch,employee=false):Promise<{added:number;existing:number;duplicates:number}|null>{
 const base=baseContext(context,id);if(!base||members.length<1||members.length>500||members.some(x=>normalizeNationalId(x.nationalId)!==x.nationalId||normalizeBeneficiaryName(x.firstName)!==x.firstName||normalizeBeneficiaryName(x.lastName)!==x.lastName||normalizeBeneficiaryMobile(x.mobile)!==x.mobile))return null;
 try{
  const path="/api/v1/partners/organizations/"+id+(employee?"/employee-beneficiaries/bulk":"/beneficiaries/bulk");
  const r=await fetcher(new URL(path,base),{method:"POST",headers:{authorization:context.authorization!,accept:"application/json","content-type":"application/json"},body:JSON.stringify({members,confirm:true}),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(30000)});
  if(!r.ok)return null;const p:unknown=await r.json();if(!object(p)||typeof p.added!=="number"||typeof p.existing!=="number"||typeof p.duplicates!=="number"||![p.added,p.existing,p.duplicates].every(n=>Number.isSafeInteger(n)&&n>=0)||p.added+p.existing+p.duplicates!==members.length)return null;
  return {added:p.added,existing:p.existing,duplicates:p.duplicates};
 }catch{return null;}
}

export type RosterExportItem=Omit<RosterItem,"id">;
export async function readBeneficiaryExport(context:Context,id:string,fetcher:typeof fetch=fetch):Promise<{items:RosterExportItem[]}|{tooLarge:true}|null>{
 const base=baseContext(context,id);if(!base)return null;
 try{
  const r=await fetcher(new URL("/api/v1/partners/organizations/"+id+"/beneficiaries/export",base),{headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(30000)});
  if(r.status===409)return {tooLarge:true};if(!r.ok)return null;
  const v:unknown=await r.json();if(!object(v)||v.organizationId!==id.toLowerCase()||!Array.isArray(v.items)||v.items.length>10000)return null;
  const items:RosterExportItem[]=[];
  for(const x of v.items){
   if(!object(x)||Object.keys(x).some(k=>!["maskedNationalId","firstName","lastName","maskedMobile","addedAtUtc","accountLinkStatus"].includes(k))||typeof x.maskedNationalId!=="string"||!/^••••••[0-9]{4}$/.test(x.maskedNationalId)||typeof x.addedAtUtc!=="string"||!Number.isFinite(Date.parse(x.addedAtUtc)))return null;
   const firstName=normalizeBeneficiaryName(x.firstName),lastName=normalizeBeneficiaryName(x.lastName);
   if((x.firstName!=null&&!firstName)||(x.lastName!=null&&!lastName)||Boolean(firstName)!==Boolean(lastName)||x.maskedMobile!=null&&(typeof x.maskedMobile!=="string"||!/^•••••••[0-9]{4}$/.test(x.maskedMobile)))return null;
   if(x.accountLinkStatus!==undefined&&(!validLinkStatus(x.accountLinkStatus)||x.accountLinkStatus==="Linked"&&!x.maskedMobile))return null;items.push({...(validLinkStatus(x.accountLinkStatus)?{accountLinkStatus:x.accountLinkStatus}:{}),maskedNationalId:x.maskedNationalId,firstName,lastName,maskedMobile:typeof x.maskedMobile==="string"?x.maskedMobile:null,addedAtUtc:x.addedAtUtc});
  }
  return {items};
 }catch{return null;}
}
