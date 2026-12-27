import "server-only";
import {customerApi} from "@/lib/customerPanelApi";
import {structuredCollectionId,structuredMonth,structuredCollectionPath,parseStructuredCollections,type StructuredCollectionSchedule} from "@/lib/structuredCollectionData";
import {brokerageApiOrigin} from "@/lib/brokerageWebTransport";
type OrganizationContext={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
export function structuredCollectionsWebEnabled(){return process.env.CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ENABLED==="true";}
export function structuredCollectionOrigin():string|null{
  const configured=process.env.CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ORIGIN;
  try{const u=new URL(configured??"");return u.protocol==="https:"&&u.origin===configured?u.origin:null;}catch{return null;}
}
export function tenantStructuredWebEnabled(){return structuredCollectionsWebEnabled()&&process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED==="true";}
export function organizationStructuredWebEnabled(){return structuredCollectionsWebEnabled()&&process.env.CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED==="true";}
async function schedule(response:Response|null,scopeId:string):Promise<StructuredCollectionSchedule|null>{
  if(!response?.ok)return null;
  try{const raw=await response.text();return raw.length<=65536?parseStructuredCollections(JSON.parse(raw),scopeId):null;}catch{return null;}
}
export async function readTenantStructuredCollections(contractId:string){
  if(!tenantStructuredWebEnabled()||!structuredCollectionId(contractId))return null;
  return schedule(await customerApi(`/api/v1/contracts/${contractId.toLowerCase()}/structured-collections`),contractId);
}
async function orgRequest(context:OrganizationContext,partnerId:string,consentId:string,month:number|null){
  if(!organizationStructuredWebEnabled()||!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization)||context.authorization.length>16391)return null;
  const origin=brokerageApiOrigin(context.base,context.allowPrivateApi===true,context.allowLocalHttp),path=structuredCollectionPath("organization",consentId,partnerId,month);
  if(!path||!origin)return null;
  try{return await fetch(new URL(path,origin),{method:month===null?"GET":"POST",headers:{authorization:context.authorization,accept:"application/json"},
      cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});}catch{return null;}
}
export async function readOrganizationStructuredCollections(context:OrganizationContext,partnerId:string,consentId:string){
  return schedule(await orgRequest(context,partnerId,consentId,null),consentId);
}
async function requestId(response:Response|null):Promise<string|null>{
  if(!response?.ok)return null;
  try{const raw=await response.text();if(raw.length>1024)return null;const item:unknown=JSON.parse(raw);
    return item&&typeof item==="object"&&"id" in item&&structuredCollectionId(item.id)?item.id.toLowerCase():null;}catch{return null;}
}
type Outcome="recorded"|"not_available"|"unconfirmed";
async function submit(get:()=>Promise<StructuredCollectionSchedule|null>,post:()=>Promise<Response|null>,month:number):Promise<Outcome>{
  if(structuredMonth(String(month))!==month)return "not_available";
  const item=(await get())?.items.find(i=>i.contractMonthNumber===month);
  if(!item)return "not_available";
  // A repeated browser submission never asks the provider to execute anything;
  // the existing semantic request is safely shown back to the same payer.
  if(item.requestId)return "recorded";
  if(!item.canRequest)return "not_available";
  const id=await requestId(await post());
  if(!id)return "unconfirmed";
  const reread=(await get())?.items.find(i=>i.contractMonthNumber===month);
  return reread?.requestId===id?"recorded":"unconfirmed";
}
export async function requestTenantStructuredCollection(contractId:string,month:number){
  if(!tenantStructuredWebEnabled()||!structuredCollectionId(contractId))return "not_available" as const;
  const exact=contractId.toLowerCase();
  return submit(()=>readTenantStructuredCollections(exact),
    ()=>customerApi(`/api/v1/contracts/${exact}/structured-collections/${month}/request`,"POST"),month);
}
export async function requestOrganizationStructuredCollection(context:OrganizationContext,partnerId:string,consentId:string,month:number){
  if(!organizationStructuredWebEnabled()||!structuredCollectionId(partnerId)||!structuredCollectionId(consentId))return "not_available" as const;
  return submit(()=>readOrganizationStructuredCollections(context,partnerId,consentId),()=>orgRequest(context,partnerId,consentId,month),month);
}
