import {bankReadContext} from "../../../bankReadContext";
import {fetchScopedReport,reportError,type ScopedReportKind} from "@/lib/scopedReportExport";
export const dynamic="force-dynamic";
export async function GET(_request:Request,{params}:{params:Promise<{kind:string;id:string;report:string}>}){
 const {kind,id,report}=await params;
 if(kind!=="bank"||!["bank-plans","bank-requests","bank-funding"].includes(report))return reportError(404);
 const ctx=await bankReadContext(report==="bank-requests");
 const funding=report!=="bank-funding"||process.env.CHARKHOONE_BANK_FUNDING_EVIDENCE_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true";
 return fetchScopedReport({enabled:ctx.enabled&&funding,authorization:ctx.authorization,base:ctx.apiBaseUrl,allowLocalHttp:ctx.allowLocalHttp,allowPrivateApi:ctx.allowInternalApiHttp},report as ScopedReportKind,id);
}
