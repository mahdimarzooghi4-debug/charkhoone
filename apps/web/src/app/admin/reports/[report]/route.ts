import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {pilotApiRequest,isAdminPreviewMode,PilotApiError} from "@/lib/pilotOperations";
import {caseStatusLabels} from "@/lib/adminCaseLabels";
import {paymentStatusLabels} from "@/lib/adminPaymentLabels";
import {reportDownload,reportError,type ScopedReportKind} from "@/lib/scopedReportExport";
export const dynamic="force-dynamic";
export async function GET(request:Request,{params}:{params:Promise<{report:string}>}){
 const {report}=await params;
 if(!["admin-cases","admin-payments","admin-users"].includes(report)||isAdminPreviewMode()||(await readAdminPanelAccess()).mode!=="admin")return reportError(404);
 const filters=new URL(request.url).searchParams;
 const key=report==="admin-users"?"search":"status";
 if([...filters.keys()].some(k=>k!==key)||filters.getAll(key).length>1)return reportError(400);
 const value=filters.get(key)??"";
 if(report==="admin-users"?value.length>120:value!==""&&!Object.hasOwn(report==="admin-cases"?caseStatusLabels:paymentStatusLabels,value))return reportError(400);
 const routes:Record<string,string>={"admin-cases":"/api/v1/pilot/cases/export","admin-payments":"/api/v1/pilot/payments/export","admin-users":"/api/v1/admin/users/directory/export"};
 try{
  const path=routes[report]+(value?"?"+new URLSearchParams({[key]:value}).toString():"");
  const raw=await pilotApiRequest<unknown>(path,{signal:AbortSignal.timeout(30000)});
  return reportDownload(raw,report as ScopedReportKind,"admin");
 }catch(e){return reportError(e instanceof PilotApiError&&e.status===409?409:404);}
}
