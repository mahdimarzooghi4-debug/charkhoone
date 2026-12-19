import { NextRequest, NextResponse } from "next/server";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isPartnerKind, partnerRegistrationEnabled } from "@/lib/adminPartnerDirectory";
import { PilotApiError, pilotApiRequest } from "@/lib/pilotOperations";

export async function POST(request: NextRequest) {
  const configured = process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin: URL;
  try { origin = new URL(configured ?? ""); } catch { return new NextResponse(null,{status:503}); }
  if (origin.protocol !== "https:" || origin.origin !== configured || request.headers.get("origin") !== origin.origin)
    return new NextResponse(null,{status:403});
  if (!partnerRegistrationEnabled()) return new NextResponse(null,{status:404});
  if ((await readAdminPanelAccess()).mode !== "admin") return new NextResponse(null,{status:403});
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null,{status:400}); }
  const kind=form.get("kind"), id=form.get("id");
  if ([...form.keys()].some(k=>!["kind","id"].includes(k)||form.getAll(k).length!==1) ||
      !isPartnerKind(kind)||typeof id!=="string"||
      !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)||
      /^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(id)) return new NextResponse(null,{status:400});
  const target=new URL("/admin/partners",origin);
  target.searchParams.set("kind",kind);
  try {
    await pilotApiRequest<void>(`/api/v1/admin/${kind}/${id}`,{method:"DELETE"});
    target.searchParams.set("result","deleted");
  } catch (error) {
    target.searchParams.set("result",error instanceof PilotApiError&&error.status===409?"delete-conflict":"delete-error");
  }
  return NextResponse.redirect(target,303);
}
