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
type Context={enabled:boolean;authorization:string|null;apiBaseUrl:string;allowPrivateApi:boolean;allowLocalHttp:boolean};
export async function requestScopedEmployee(context:Context,kind:Kind,operation:{type:"list";page:number}|{type:"overview";partnerId:string},fetcher:typeof fetch=fetch):Promise<{type:"list";data:ScopedEmployeePage}|{type:"overview";data:ScopedEmployeePartner}|null>{
 if(!context.enabled||(kind!=="bank"&&kind!=="organization")||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization))return null;
 let origin:URL;
 try{
  origin=new URL(context.apiBaseUrl);if(origin.username||origin.password||origin.pathname!=="/"||origin.search||origin.hash||
   (origin.protocol!=="https:"&&!(context.allowPrivateApi&&origin.origin==="http://api:8080")&&
   !(context.allowLocalHttp&&origin.protocol==="http:"&&["127.0.0.1","localhost"].includes(origin.hostname))))return null;
 }catch{return null;}
 let path="/api/v1/partners/"+(kind==="bank"?"banks":"organizations");
 if(operation.type==="list"){if(!Number.isInteger(operation.page)||operation.page<1||operation.page>10000)return null;path+="/employee-own?page="+operation.page;}
 else{if(!id(operation.partnerId))return null;path+="/"+operation.partnerId.toLowerCase()+"/employee-overview";}
 try{
  const response=await fetcher(new URL(path,origin),{method:"GET",headers:{authorization:context.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  if(!response.ok)return null;
  const raw=await response.json();
  if(operation.type==="list"){const data=parseScopedEmployeePage(raw,operation.page);return data?{type:"list",data}:null;}
  const data=parseScopedEmployeePartner(raw,operation.partnerId);return data?{type:"overview",data}:null;
 }catch{return null;}
}
