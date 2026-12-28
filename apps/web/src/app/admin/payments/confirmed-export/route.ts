import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest,PilotApiError } from "@/lib/pilotOperations";
import { confirmedPaymentDownload,confirmedPaymentReportError } from "@/lib/confirmedPaymentWorkbook";
export const dynamic="force-dynamic";
export async function GET(request:Request){
  if(isAdminPreviewMode()||(await readAdminPanelAccess()).mode!=="admin")return confirmedPaymentReportError(404);
  if(new URL(request.url).search)return confirmedPaymentReportError(400);
  try{
    const raw=await pilotApiRequest<unknown>("/api/v1/admin/confirmed-payments/export",{signal:AbortSignal.timeout(30000)});
    return confirmedPaymentDownload(raw,"admin",null);
  }catch(e){return confirmedPaymentReportError(e instanceof PilotApiError&&e.status===409?409:404);}
}
