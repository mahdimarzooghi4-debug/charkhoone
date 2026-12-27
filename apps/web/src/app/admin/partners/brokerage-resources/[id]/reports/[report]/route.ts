import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest,PilotApiError } from "@/lib/pilotOperations";
import { brokerageId } from "@/lib/brokeragePortalData";
import { isBrokerageProfitReportKind } from "@/lib/brokerageProfitData";
import { reportDownload,reportError } from "@/lib/scopedReportExport";
export const dynamic="force-dynamic";
export async function GET(request:Request,{params}:{params:Promise<{id:string;report:string}>}){
  const {id,report}=await params;
  if(!brokerageId(id)||!isBrokerageProfitReportKind(report)||isAdminPreviewMode()||(await readAdminPanelAccess()).mode!=="admin")return reportError(404);
  if(new URL(request.url).search)return reportError(400);
  const scope=id.toLowerCase(),path="/api/v1/admin/brokerages/"+scope+(report==="brokerage-resources"?"/resources/export":"/monthly-profits/export");
  try{
    const raw=await pilotApiRequest<unknown>(path,{signal:AbortSignal.timeout(30000)});
    return reportDownload(raw,report,scope);
  }catch(error){return reportError(error instanceof PilotApiError&&error.status===409?409:404);}
}
