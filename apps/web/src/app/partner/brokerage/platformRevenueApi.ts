import "server-only";
import {headers} from "next/headers";
import {brokerageId} from "@/lib/brokeragePortalData";
import {brokerageAuthorization,brokerageApiOrigin} from "@/lib/brokerageWebTransport";
import {parsePlatformRevenue,platformRevenueWebEnabled,parsePlatformRevenueForm} from "@/lib/brokeragePlatformRevenue";
import {getBrokerageOverview} from "./portalApi";
import {BROKERAGE_PROFIT_ORIGIN} from "./profitApi";

async function request(id:string,input?:NonNullable<ReturnType<typeof parsePlatformRevenueForm>>){
 if(!brokerageId(id)||!platformRevenueWebEnabled()||process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED!=="true")return null;
 const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
 const authorization=brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
 const base=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development);
 if(!authorization||!base||input&&(!ingress||h.get("origin")!==BROKERAGE_PROFIT_ORIGIN))return null;
 try{const r=await fetch(new URL("/api/v1/brokerages/"+id.toLowerCase()+"/platform-revenue",base),{method:input?"POST":"GET",headers:{authorization,accept:"application/json",...(input?{"content-type":"application/json"}:{})},...(input?{body:JSON.stringify(input)}:{}),cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});
 return r.ok?await r.json():null;}catch{return null;}
}
export async function readPlatformRevenue(id:string){return parsePlatformRevenue(await request(id),id);}
export async function submitPlatformRevenue(id:string,input:NonNullable<ReturnType<typeof parsePlatformRevenueForm>>){
 if(!await getBrokerageOverview(id))return false;
 const result=await request(id,input);return result?.id===input.id;
}
