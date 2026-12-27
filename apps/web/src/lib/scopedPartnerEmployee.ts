type Kind="bank"|"organization";
const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
export type ScopedEmployeePartner={partnerId:string;name:string};
export type ScopedEmployeePage={page:number;hasMore:boolean;items:ScopedEmployeePartner[]};
export function parseScopedEmployeePartner(v:unknown,expected?:string):ScopedEmployeePartner|null{
 if(!v||typeof v!=="object"||Array.isArray(v))return null;
 const x=v as Record<string,unknown>;
 if(Object.keys(x).some(k=>!["partnerId","name"].includes(k))||!id(x.partnerId)||expected!==undefined&&x.partnerId!==expected.toLowerCase()||
    typeof x.name!=="string"||!x.name.trim()||x.name.length>150)return null;
 return {partnerId:x.partnerId.toLowerCase(),name:x.name};
}
export function parseScopedEmployeePage(v:unknown,page:number):ScopedEmployeePage|null{
 if(!v||typeof v!=="object"||Array.isArray(v)||!Number.isInteger(page)||page<1||page>10000)return null;
 const x=v as Record<string,unknown>;
 if(Object.keys(x).some(k=>!["page","hasMore","items"].includes(k))||x.page!==page||typeof x.hasMore!=="boolean"||
   !Array.isArray(x.items)||x.items.length>25||(x.hasMore&&x.items.length!==25))return null;
 const items:ScopedEmployeePartner[]=[];
 for(const raw of x.items){const item=parseScopedEmployeePartner(raw);if(!item||items.some(y=>y.partnerId===item.partnerId))return null;items.push(item);}
 return {page,hasMore:x.hasMore,items};
}
export type ScopedEmployeePlanPage={partnerId:string;name:string;page:number;hasMore:boolean;items:{id:string;title:string;version:string;bankName:string;termMonths:number;interestTerms:string}[]};
export function parseScopedEmployeePlans(v:unknown,expected:string,page:number):ScopedEmployeePlanPage|null{
 if(!v||typeof v!=="object"||Array.isArray(v))return null;
 const x=v as Record<string,unknown>;
 if(Object.keys(x).some(k=>!["partnerId","name","page","hasMore","items"].includes(k))||x.partnerId!==expected.toLowerCase()||typeof x.name!=="string"||!x.name.trim()||x.name.length>150||x.page!==page||typeof x.hasMore!=="boolean"||!Array.isArray(x.items)||x.items.length>25||(x.hasMore&&x.items.length!==25))return null;
 const items:ScopedEmployeePlanPage["items"]=[];for(const raw of x.items){
  if(!raw||typeof raw!=="object"||Array.isArray(raw))return null;const p=raw as Record<string,unknown>;
  if(Object.keys(p).some(k=>!["id","title","version","bankName","termMonths","interestTerms"].includes(k))||!id(p.id)||items.some(y=>y.id===p.id)||typeof p.title!=="string"||p.title.length>120||typeof p.version!=="string"||p.version.length>64||typeof p.bankName!=="string"||p.bankName.length>150||typeof p.termMonths!=="number"||!Number.isInteger(p.termMonths)||p.termMonths<1||p.termMonths>120||typeof p.interestTerms!=="string"||p.interestTerms.length>500)return null;
  items.push({id:p.id,title:p.title,version:p.version,bankName:p.bankName,termMonths:p.termMonths,interestTerms:p.interestTerms});
 }return {partnerId:expected.toLowerCase(),name:x.name,page,hasMore:x.hasMore,items};
}
type ScopedPaged<T>={partnerId:string;name:string;page:number;hasMore:boolean;items:T[]};
export type ScopedEmployeeStatusPage=ScopedPaged<{id:string;title:string;version:string;status:string;createdAtUtc:string}>;
export type ScopedEmployeeRosterPage=ScopedPaged<{id:string;firstName:string|null;lastName:string|null;maskedNationalId:string;maskedMobile:string|null;addedAtUtc:string}>;
function parseScopedDataPage<T extends {id:string}>(v:unknown,expected:string,page:number,parse:(x:Record<string,unknown>)=>T|null):ScopedPaged<T>|null{
 if(!v||typeof v!=="object"||Array.isArray(v))return null;
 const x=v as Record<string,unknown>;
 if(Object.keys(x).some(k=>!["partnerId","name","page","hasMore","items"].includes(k))||x.partnerId!==expected.toLowerCase()||typeof x.name!=="string"||!x.name.trim()||x.name.length>150||x.page!==page||typeof x.hasMore!=="boolean"||!Array.isArray(x.items)||x.items.length>25||(x.hasMore&&x.items.length!==25))return null;
 const items:T[]=[];for(const raw of x.items){if(!raw||typeof raw!=="object"||Array.isArray(raw))return null;const p=parse(raw as Record<string,unknown>);if(!p||items.some(y=>y.id===p.id))return null;items.push(p);}
 return {partnerId:expected.toLowerCase(),name:x.name,page,hasMore:x.hasMore,items};
}
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<=64&&Number.isFinite(Date.parse(v));
export function parseScopedEmployeeStatus(v:unknown,expected:string,page:number,type:"requests"|"cases"):ScopedEmployeeStatusPage|null{
 const statuses=type==="requests"?["BankApprovalPending","FundingPending","ApprovedFunded"]:["ContractLinked","PlanBound","AwaitingStructuredProcessing","ClosedUnbound"];
 return parseScopedDataPage(v,expected,page,p=>{
  if(Object.keys(p).some(k=>!["id","title","version","status","createdAtUtc"].includes(k))||!id(p.id)||typeof p.title!=="string"||p.title.length>120||typeof p.version!=="string"||p.version.length>64||typeof p.status!=="string"||!statuses.includes(p.status)||!date(p.createdAtUtc))return null;
  return {id:p.id,title:p.title,version:p.version,status:p.status,createdAtUtc:p.createdAtUtc};
 });
}
export function parseScopedEmployeeRoster(v:unknown,expected:string,page:number):ScopedEmployeeRosterPage|null{
 return parseScopedDataPage(v,expected,page,p=>{
  if(Object.keys(p).some(k=>!["id","firstName","lastName","maskedNationalId","maskedMobile","addedAtUtc"].includes(k))||!id(p.id)||
     !(p.firstName===null||typeof p.firstName==="string"&&p.firstName.length<=80)||!(p.lastName===null||typeof p.lastName==="string"&&p.lastName.length<=80)||
     typeof p.maskedNationalId!=="string"||!/^••••••[0-9]{4}$/.test(p.maskedNationalId)||!(p.maskedMobile===null||typeof p.maskedMobile==="string"&&/^•••••••[0-9]{4}$/.test(p.maskedMobile))||!date(p.addedAtUtc))return null;
  return {id:p.id,firstName:p.firstName,lastName:p.lastName,maskedNationalId:p.maskedNationalId,maskedMobile:p.maskedMobile,addedAtUtc:p.addedAtUtc};
 });
}
export type ScopedEmployeeOperation={type:"list";page:number}|{type:"overview";partnerId:string}|{type:"plans"|"requests"|"cases"|"roster"|"roster-register";partnerId:string;page:number};
type Context={enabled:boolean;authorization:string|null;apiBaseUrl:string;allowPrivateApi:boolean;allowLocalHttp:boolean};
export async function requestScopedEmployee(context:Context,kind:Kind,operation:ScopedEmployeeOperation,fetcher:typeof fetch=fetch):Promise<{type:"list";data:ScopedEmployeePage}|{type:"overview";data:ScopedEmployeePartner}|{type:"plans";data:ScopedEmployeePlanPage}|{type:"requests"|"cases";data:ScopedEmployeeStatusPage}|{type:"roster";data:ScopedEmployeeRosterPage}|{type:"roster-register";data:{partnerId:string;canRegister:true}}|null>{
 if(!context.enabled||(kind!=="bank"&&kind!=="organization")||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization))return null;
 let origin:URL;
 try{
  origin=new URL(context.apiBaseUrl);if(origin.username||origin.password||origin.pathname!=="/"||origin.search||origin.hash||
   (origin.protocol!=="https:"&&!(context.allowPrivateApi&&origin.origin==="http://api:8080")&&
   !(context.allowLocalHttp&&origin.protocol==="http:"&&["127.0.0.1","localhost"].includes(origin.hostname))))return null;
 }catch{return null;}
 let path="/api/v1/partners/"+(kind==="bank"?"banks":"organizations");
 if(operation.type==="list"){if(!Number.isInteger(operation.page)||operation.page<1||operation.page>10000)return null;path+="/employee-own?page="+operation.page;}
 else{if(!id(operation.partnerId))return null;path+="/"+operation.partnerId.toLowerCase();if(operation.type==="overview")path+="/employee-overview";else {if((operation.type!=="plans"&&operation.type!=="requests"&&operation.type!=="cases"&&operation.type!=="roster"&&operation.type!=="roster-register")||(kind==="bank"&&(operation.type==="cases"||operation.type==="roster"||operation.type==="roster-register"))||(kind==="organization"&&operation.type==="requests")||!Number.isInteger(operation.page)||operation.page<1||operation.page>10000)return null;path+="/employee-"+operation.type+"?page="+operation.page;}}
 try{
  const response=await fetcher(new URL(path,origin),{method:"GET",headers:{authorization:context.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  if(!response.ok)return null;
  const raw=await response.json();
  if(operation.type==="list"){const data=parseScopedEmployeePage(raw,operation.page);return data?{type:"list",data}:null;}
  if(operation.type==="plans"){const data=parseScopedEmployeePlans(raw,operation.partnerId,operation.page);return data?{type:"plans",data}:null;}
  if(operation.type==="requests"||operation.type==="cases"){const data=parseScopedEmployeeStatus(raw,operation.partnerId,operation.page,operation.type);return data?{type:operation.type,data}:null;}
  if(operation.type==="roster-register"){if(!raw||typeof raw!=="object"||Array.isArray(raw)||Object.keys(raw).some(k=>!["partnerId","canRegister"].includes(k))||raw.partnerId!==operation.partnerId.toLowerCase()||raw.canRegister!==true)return null;return {type:"roster-register",data:{partnerId:raw.partnerId,canRegister:true}};}
  if(operation.type==="roster"){const data=parseScopedEmployeeRoster(raw,operation.partnerId,operation.page);return data?{type:"roster",data}:null;}
  const data=parseScopedEmployeePartner(raw,operation.partnerId);return data?{type:"overview",data}:null;
 }catch{return null;}
}
