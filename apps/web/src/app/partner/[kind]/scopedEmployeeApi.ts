import "server-only";
import {headers} from "next/headers";
import {bankIngressAuthorization} from "@/lib/bankIngressAuthorization";
import {brokerageAuthorization} from "@/lib/brokerageWebTransport";
import {requestScopedEmployee} from "@/lib/scopedPartnerEmployee";

export async function scopedEmployeeRequest(kind:"bank"|"organization",operation:{type:"list";page:number}|{type:"overview";partnerId:string}){
 const h=await headers(),dev=process.env.NODE_ENV==="development";
 const ingress=kind==="bank"?process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true":process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true";
 const enabled=(kind==="bank"?process.env.CHARKHOONE_BANK_EMPLOYEE_WEB_ENABLED==="true":process.env.CHARKHOONE_ORGANIZATION_EMPLOYEE_WEB_ENABLED==="true")&&(ingress||dev);
 const authorization=kind==="bank"?bankIngressAuthorization(kind,ingress,h.get("authorization"),h.get("x-forwarded-access-token")):brokerageAuthorization(ingress,dev,h.get("authorization"),h.get("x-forwarded-access-token"));
 return requestScopedEmployee({enabled,authorization,apiBaseUrl:process.env.CHARKHOONE_API_BASE_URL??"",allowPrivateApi:ingress,allowLocalHttp:dev},kind,operation);
}
