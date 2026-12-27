import "server-only";
import { headers } from "next/headers";
import { brokerageNameFromVerifiedAuthorization } from "@/lib/brokerageDisplay";
import { brokerageAuthorization,brokerageApiOrigin } from "@/lib/brokerageWebTransport";
import { brokerageId, brokeragePageNumber, parseOwnBrokeragePage, parseBrokerageOverview, parseBrokerageAgreementPage, parseBrokerageEmployeePage,parseBrokerageEmployeeOverview } from "@/lib/brokeragePortalData";

async function request(path: string): Promise<unknown | null> {
  if (process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED !== "true") return null;
  const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
  const authorization=brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
  const origin=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development);
  if(!authorization||!origin)return null;
  try {
    const response=await fetch(new URL(path,origin),{method:"GET",headers:{authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
    if(!response.ok) return null;
    const body=await response.text(); if(body.length>65536)return null;
    return JSON.parse(body) as unknown;
  } catch { return null; }
}
export async function listOwnBrokerages(page: number) {
  if (brokeragePageNumber(String(page))===null) return null;
  return parseOwnBrokeragePage(await request(`/api/v1/brokerages/own?page=${page}`),page);
}
export async function getBrokerageOverview(id:string) {
  if (!brokerageId(id)) return null;
  return parseBrokerageOverview(await request(`/api/v1/brokerages/${id.toLowerCase()}/overview`),id);
}
export async function getBrokerageAgreements(id:string,page:number) {
  if(process.env.CHARKHOONE_BROKERAGE_AGREEMENTS_WEB_ENABLED!=="true"||!brokerageId(id)||brokeragePageNumber(String(page))===null) return null;
  return parseBrokerageAgreementPage(await request(`/api/v1/brokerages/${id.toLowerCase()}/agreements?page=${page}`),id,page);
}

export async function readOwnPendingActivation():Promise<string|null>{
  if(process.env.CHARKHOONE_BROKERAGE_ACTIVATION_WEB_ENABLED!=="true")return null;
  const raw=await request("/api/v1/brokerages/initial-activation/pending");
  if(!raw||typeof raw!=="object"||!("items" in raw)||!Array.isArray(raw.items)||raw.items.length!==1||!brokerageId(raw.items[0]))return null;
  return raw.items[0];
}

export async function confirmBrokerageActivation(id:string):Promise<boolean>{
  if(!brokerageId(id)||process.env.CHARKHOONE_BROKERAGE_ACTIVATION_WEB_ENABLED!=="true")return false;
  const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true";
  if(!ingress||h.get("origin")!=="https://char-khoone.ir")return false;
  const auth=brokerageAuthorization(true,false,h.get("authorization"),h.get("x-forwarded-access-token"));
  const origin=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,true,false);
  if(!auth||!origin)return false;
  try {const response=await fetch(new URL(`/api/v1/brokerages/${id}/initial-activation/confirm`,origin),{method:"POST",headers:{authorization:auth,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});return response.status===204;}catch{return false;}
}

/** Display data only. Call after the exact scoped manager API has succeeded. */
export async function brokerageOperatorName():Promise<string|null>{
  const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
  return brokerageNameFromVerifiedAuthorization(brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token")));
}

export async function listOwnBrokerageEmployeeWorkspaces(page:number){
  if(process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED!=="true"||brokeragePageNumber(String(page))===null)return null;
  return parseBrokerageEmployeePage(await request("/api/v1/brokerages/employee-own?page="+page),page);
}
export async function getBrokerageEmployeeOverview(id:string){
  if(process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED!=="true"||!brokerageId(id))return null;
  return parseBrokerageEmployeeOverview(await request("/api/v1/brokerages/"+id.toLowerCase()+"/employee-overview"),id);
}

export async function getBrokerageEmployeeAgreements(id:string,page:number){
 if(process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED!=="true"||process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_AGREEMENTS_WEB_ENABLED!=="true"||
    !brokerageId(id)||brokeragePageNumber(String(page))===null)return null;
 return parseBrokerageAgreementPage(await request("/api/v1/brokerages/"+id.toLowerCase()+"/employee-agreements?page="+page),id,page);
}
