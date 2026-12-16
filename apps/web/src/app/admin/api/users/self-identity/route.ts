import { NextRequest, NextResponse } from "next/server";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { pilotApiRequest } from "@/lib/pilotOperations";
import { selfIdentityActivationEnabled, selfIdentityOrigin, validSelfIdentityConfirmation } from "@/lib/adminSelfIdentity";

export async function POST(request: NextRequest) {
  if (!selfIdentityActivationEnabled(process.env)) return new NextResponse(null, {status:404});
  const origin = selfIdentityOrigin(process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN, request.headers.get("origin"));
  if (!origin || (await readAdminPanelAccess()).mode !== "admin") return new NextResponse(null, {status:403});
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null, {status:400}); }
  if (!validSelfIdentityConfirmation(form)) return new NextResponse(null, {status:400});
  const dest = new URL("/admin/users/internal-staff", origin);
  try {
    // No target identifier is accepted. API verifies the bearer and binds its own subject.
    await pilotApiRequest<void>("/api/v1/mobile/account/activate", {method:"POST"});
    dest.searchParams.set("identityResult","saved");
  } catch { dest.searchParams.set("identityResult","error"); }
  return NextResponse.redirect(dest,303);
}
