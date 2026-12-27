const id=(value:unknown):value is string=>typeof value==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(value)&&value!=="00000000-0000-0000-0000-000000000000";
export const profitCapabilities=["resources.read","profits.report","profits.request"] as const;
export type ProfitCapability=typeof profitCapabilities[number];
export const isProfitCapability=(value:unknown):value is ProfitCapability=>typeof value==="string"&&profitCapabilities.some(x=>x===value);
export type EmployeeProfitGrants={brokerageId:string;canGrant:boolean;eligibleUserIds:string[];items:{userId:string;capability:ProfitCapability;granted:boolean}[]};
export function parseEmployeeProfitGrants(value:unknown,brokerageId:string):EmployeeProfitGrants|null {
 if(!id(brokerageId)||!value||typeof value!=="object"||Array.isArray(value))return null;
 const v=value as Record<string,unknown>;
 if(Object.keys(v).some(k=>!["brokerageId","canGrant","eligibleUserIds","items"].includes(k))||
    v.brokerageId!==brokerageId||typeof v.canGrant!=="boolean"||
    !Array.isArray(v.eligibleUserIds)||v.eligibleUserIds.length>1000||!v.eligibleUserIds.every(id)||new Set(v.eligibleUserIds).size!==v.eligibleUserIds.length||
    !Array.isArray(v.items)||v.items.length>3000)return null;
 const items:EmployeeProfitGrants["items"]=[];
 const seen=new Set<string>(),eligible=new Set<string>(v.eligibleUserIds);
 for(const raw of v.items){
  if(!raw||typeof raw!=="object"||Array.isArray(raw)||Object.keys(raw).some(k=>!["userId","capability","granted"].includes(k))||
     !id(raw.userId)||!isProfitCapability(raw.capability)||typeof raw.granted!=="boolean"||
     raw.granted&&!eligible.has(raw.userId))return null;
  const key=raw.userId+":"+raw.capability;
  if(seen.has(key))return null;
  seen.add(key);items.push({userId:raw.userId,capability:raw.capability,granted:raw.granted});
 }
 return {brokerageId,canGrant:v.canGrant,eligibleUserIds:v.eligibleUserIds,items};
}
type Config={enabled:boolean;authorization:string|null;apiOrigin:URL|null;browserOrigin:string|null;configuredBrowserOrigin:string|undefined};
export type EmployeeProfitOperation={type:"list"}|{type:"grant"|"revoke";userId:string;capability:ProfitCapability};
export async function requestEmployeeProfitGrant(config:Config,brokerageId:string,operation:EmployeeProfitOperation,fetcher:typeof fetch=fetch):Promise<{type:"list";data:EmployeeProfitGrants}|{type:"grant"|"revoke"}|null>{
 const brokerage=brokerageId.toLowerCase();
 if(!config.enabled||!id(brokerage)||!config.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(config.authorization)||!config.apiOrigin)return null;
 let path="/api/v1/brokerages/"+brokerage+"/staff",method="GET";
 if(operation.type==="list")path+="/employee-profit-grants";
 else{
  const user=typeof operation.userId==="string"?operation.userId.toLowerCase():"";
  if(!id(user)||!isProfitCapability(operation.capability)||(operation.type!=="grant"&&operation.type!=="revoke")||
      !config.configuredBrowserOrigin||config.browserOrigin!==config.configuredBrowserOrigin)return null;
  path+="/"+user+"/profit-access/"+operation.capability+(operation.type==="revoke"?"/revoke":"");
  method=operation.type==="revoke"?"POST":"PUT";
 }
 try{
  const response=await fetcher(new URL(path,config.apiOrigin),{method,headers:{authorization:config.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
  if(operation.type!=="list")return response.status===204?{type:operation.type}:null;
  if(!response.ok)return null;
  const text=await response.text();if(text.length>500000)return null;
  const data=parseEmployeeProfitGrants(JSON.parse(text),brokerage);return data?{type:"list",data}:null;
 }catch{return null;}
}
