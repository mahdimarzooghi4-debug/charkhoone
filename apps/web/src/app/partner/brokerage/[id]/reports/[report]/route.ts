import {headers} from "next/headers";
import {brokerageAuthorization,brokerageApiOrigin} from "@/lib/brokerageWebTransport";
import {fetchScopedReport,reportError,type ScopedReportKind} from "@/lib/scopedReportExport";
import {isBrokerageProfitReportKind} from "@/lib/brokerageProfitData";
export const dynamic="force-dynamic";
export async function GET(request:Request,{params}:{params:Promise<{id:string;report:string}>}){
 const {id,report}=await params;
 const profitReport=isBrokerageProfitReportKind(report);
 if(report!=="brokerage-agreements"&&report!=="brokerage-evidence"&&report!=="brokerage-staff"&&!profitReport)return reportError(404);
 if(profitReport&&new URL(request.url).search)return reportError(400);
 const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
 const auth=brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
 const origin=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development);
 const enabled=report==="brokerage-staff"?process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED==="true":process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED==="true" && (profitReport?true:report==="brokerage-agreements"?process.env.CHARKHOONE_BROKERAGE_AGREEMENTS_WEB_ENABLED==="true":process.env.CHARKHOONE_BROKERAGE_DOCUMENTARY_WEB_ENABLED==="true");
 if(!origin)return reportError(404);
 return fetchScopedReport({enabled,authorization:auth,base:origin.toString(),allowLocalHttp:development,allowPrivateApi:ingress},report as ScopedReportKind,id);
}
