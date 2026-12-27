const id=(value:unknown):value is string=>typeof value==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value)&&value!=="00000000-0000-0000-0000-000000000000";
export type EmployeeAgreementGrants={brokerageId:string;canGrant:boolean;eligibleUserIds:string[];items:{userId:string;granted:boolean}[]};
export function parseEmployeeAgreementGrants(value:unknown,brokerageId:string):EmployeeAgreementGrants|null {
 if(!id(brokerageId)||!value||typeof value!=="object")return null;
 const v=value as Record<string,unknown>;
 if(v.brokerageId!==brokerageId.toLowerCase()||typeof v.canGrant!=="boolean"||
   !Array.isArray(v.eligibleUserIds)||v.eligibleUserIds.length>1000||!v.eligibleUserIds.every(id)||new Set(v.eligibleUserIds).size!==v.eligibleUserIds.length||
   !Array.isArray(v.items)||v.items.length>1000)return null;
 const items:EmployeeAgreementGrants["items"]=[];
 for(const raw of v.items){
  if(!raw||typeof raw!=="object"||Object.keys(raw).some(k=>!["userId","granted"].includes(k))||!id(raw.userId)||typeof raw.granted!=="boolean"||
    items.some(x=>x.userId===raw.userId)||raw.granted&&!v.eligibleUserIds.includes(raw.userId))return null;
  items.push({userId:raw.userId,granted:raw.granted});
 }
 return {brokerageId:brokerageId.toLowerCase(),canGrant:v.canGrant,eligibleUserIds:v.eligibleUserIds,items};
}
type Config={enabled:boolean;authorization:string|null;apiOrigin:URL|null;browserOrigin:string|null;configuredBrowserOrigin:string|undefined};
export type EmployeeAgreementOperation={type:"list"}|{type:"grant"|"revoke";userId:string};
export async function requestEmployeeAgreementGrant(config:Config,brokerageId:string,operation:EmployeeAgreementOperation,fetcher:typeof fetch=fetch):Promise<{type:"list";data:EmployeeAgreementGrants}|{type:"grant"|"revoke"}|null>{
 if(!config.enabled||!id(brokerageId)||!config.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(config.authorization)||!config.apiOrigin)return null;
 let path="/api/v1/brokerages/"+brokerageId.toLowerCase()+"/staff",method="GET";
 if(operation.type==="list")path+="/employee-agreement-grants";
 else{
  if(!id(operation.userId)||!config.configuredBrowserOrigin||config.browserOrigin!==config.configuredBrowserOrigin)return null;
  path+="/"+operation.userId.toLowerCase()+"/agreement-access"+(operation.type==="revoke"?"/revoke":"");
  method=operation.type==="revoke"?"POST":"PUT";
 }
 try{
  const response=await fetcher(new URL(path,config.apiOrigin),{method,headers:{authorization:config.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  if(operation.type!=="list")return response.status===204?{type:operation.type}:null;
  if(!response.ok)return null;
  const data=parseEmployeeAgreementGrants(await response.json(),brokerageId);return data?{type:"list",data}:null;
 }catch{return null;}
}
