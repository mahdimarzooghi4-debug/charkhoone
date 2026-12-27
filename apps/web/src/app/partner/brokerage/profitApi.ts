import "server-only";
import { headers } from "next/headers";
import { brokerageAuthorization, brokerageApiOrigin } from "@/lib/brokerageWebTransport";
import { brokerageId, brokeragePageNumber } from "@/lib/brokeragePortalData";
import { parseResourcesPage,parseMonthlyProfitPage,parseEmployeeProfitCapabilities,profitMutationPath,type ProfitMutation } from "@/lib/brokerageProfitData";

import { getBrokerageOverview,getBrokerageEmployeeOverview } from "./portalApi";

export const BROKERAGE_PROFIT_ORIGIN="https://char-khoone.ir";
export function brokerageProfitWebEnabled(){
  return process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true";
}
async function request(path:string,mutation?:ProfitMutation):Promise<unknown|null>{
  if(process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED!=="true")return null;
  const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
  const authorization=brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
  const origin=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development);
  if(!authorization||!origin||(mutation&&(!ingress||h.get("origin")!==BROKERAGE_PROFIT_ORIGIN)))return null;
  try{
    const body=mutation?.action==="report"?JSON.stringify(mutation.input):undefined;
    const response=await fetch(new URL(path,origin),{method:mutation?"POST":"GET",headers:{authorization,accept:"application/json",...(body?{"content-type":"application/json"}:{})},body,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});
    if(!response.ok)return null;
    const raw=await response.text();
    if(raw.length>150000)return null;
    return JSON.parse(raw) as unknown;
  }catch{return null;}
}
export async function readResources(id:string,page:number){
  if(!brokerageId(id)||brokeragePageNumber(String(page))!==page)return null;
  return parseResourcesPage(await request("/api/v1/brokerages/"+id.toLowerCase()+"/resources?page="+page),id,page);
}
export async function readMonthlyProfit(id:string,page:number){
  if(!brokerageId(id)||brokeragePageNumber(String(page))!==page)return null;
  return parseMonthlyProfitPage(await request("/api/v1/brokerages/"+id.toLowerCase()+"/monthly-profits?page="+page),id,page);
}
export async function readEmployeeProfitCapabilities(id:string){
  if(process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED!=="true"||!brokerageId(id))return null;
  return parseEmployeeProfitCapabilities(await request("/api/v1/brokerages/"+id.toLowerCase()+"/employee-profit-capabilities"),id);
}
export async function submitProfit(id:string,mutation:ProfitMutation):Promise<boolean>{
  const path=profitMutationPath(id,mutation);
  if(!path||!brokerageProfitWebEnabled())return false;
  const h=await headers();
  if(h.get("origin")!==BROKERAGE_PROFIT_ORIGIN)return false;
  // Do not infer an employee's grant from agreement access or a role label.
  // Read the active exact workspace and the separate capability before posting.
  const manager=await getBrokerageOverview(id);
  if(!manager){
    if(!await getBrokerageEmployeeOverview(id))return false;
    const grant=await readEmployeeProfitCapabilities(id);
    if(!(mutation.action==="report"?grant?.profitsReport:grant?.profitsRequest))return false;
  }
  const raw=await request(path,mutation);
  const expected=mutation.action==="report"?mutation.input.id:mutation.reportId;
  // Acknowledgement only; actual report or request status is read back on the page.
  return !!raw&&typeof raw==="object"&&!Array.isArray(raw)&&
    "id" in raw&&typeof raw.id==="string"&&raw.id.toLowerCase()===expected.toLowerCase();
}
