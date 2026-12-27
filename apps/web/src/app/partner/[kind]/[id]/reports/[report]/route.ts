import {bankReadContext} from "../../../bankReadContext";
import {organizationContext} from "../../../organizationContext";
import {headers} from "next/headers";
import {brokerageAuthorization} from "@/lib/brokerageWebTransport";
import {bankIngressAuthorization} from "@/lib/bankIngressAuthorization";
import {exportConfirmedPayments} from "@/lib/confirmedPaymentTransport";
import {confirmedPaymentReportError} from "@/lib/confirmedPaymentWorkbook";
import {fetchScopedReport,reportError,type ScopedReportKind} from "@/lib/scopedReportExport";
export const dynamic="force-dynamic";
export async function GET(request:Request,{params}:{params:Promise<{kind:string;id:string;report:string}>}){
 const {kind,id,report}=await params;
 if(report==="bank-confirmed-payments"||report==="organization-confirmed-payments"){
  if(new URL(request.url).search)return confirmedPaymentReportError(400);
  if(kind==="bank"&&report==="bank-confirmed-payments"){
   const ctx=await bankReadContext();
   return exportConfirmedPayments({enabled:ctx.enabled,authorization:ctx.authorization,base:ctx.apiBaseUrl,allowLocalHttp:ctx.allowLocalHttp,allowPrivateApi:ctx.allowInternalApiHttp},"bank",id);
  }
  if(kind==="organization"&&report==="organization-confirmed-payments")
   return exportConfirmedPayments(await organizationContext(),"organization",id);
  return confirmedPaymentReportError(404);
 }

 if((kind==="bank"&&report==="bank-staff")||(kind==="organization"&&report==="organization-staff")){
  const h=await headers(),development=process.env.NODE_ENV==="development",ingress=kind==="bank"?process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true":process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true";
  const authorization=kind==="bank"?bankIngressAuthorization(kind,ingress,h.get("authorization"),h.get("x-forwarded-access-token")):brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
  return fetchScopedReport({enabled:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED==="true"&&(ingress||development),authorization,base:process.env.CHARKHOONE_API_BASE_URL??"",allowLocalHttp:development,allowPrivateApi:ingress},report,id);
 }
 if(kind==="organization"){
  if(report!=="organization-plans"&&report!=="organization-evidence")return reportError(404);
  const ctx=await organizationContext();
  return fetchScopedReport({...ctx,enabled:ctx.enabled&&(report!=="organization-evidence"||process.env.CHARKHOONE_ORGANIZATION_PAYMENT_EVIDENCE_WEB_ENABLED==="true")},report,id);
 }
 if(kind!=="bank"||!["bank-plans","bank-requests","bank-funding"].includes(report))return reportError(404);
 const ctx=await bankReadContext(report==="bank-requests");
 const funding=report!=="bank-funding"||process.env.CHARKHOONE_BANK_FUNDING_EVIDENCE_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true";
 return fetchScopedReport({enabled:ctx.enabled&&funding,authorization:ctx.authorization,base:ctx.apiBaseUrl,allowLocalHttp:ctx.allowLocalHttp,allowPrivateApi:ctx.allowInternalApiHttp},report as ScopedReportKind,id);
}
