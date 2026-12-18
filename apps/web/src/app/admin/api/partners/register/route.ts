import { NextRequest, NextResponse } from "next/server";
import { isPartnerKind, partnerRegistrationEnabled, registerPartner } from "@/lib/adminPartnerDirectory";

export async function POST(request: NextRequest) {
  // A separately configured exact public origin avoids trusting forwarded host headers.
  const configured = process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin: URL;
  try { origin = new URL(configured ?? ""); } catch { return new NextResponse(null, { status: 503 }); }
  if (origin.protocol !== "https:" || origin.origin !== configured || request.headers.get("origin") !== origin.origin)
    return new NextResponse(null, { status: 403 });
  if (!partnerRegistrationEnabled()) return new NextResponse(null, { status: 404 });
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null, { status: 400 }); }
  const kind = form.get("kind"), id = form.get("id"), name = form.get("name");
  const allowed = new Set(["kind", "id", "name"]);
  if ([...form.keys()].some(key => !allowed.has(key) || form.getAll(key).length !== 1) ||
      !isPartnerKind(kind) || typeof id !== "string" ||
      !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id) ||
      /^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(id) ||
      typeof name !== "string" || !name.trim() || name.trim().length > 120)
    return new NextResponse(null, { status: 400 });
  const target = new URL("/admin/partners", origin);
  target.searchParams.set("kind", kind);
  try {
    await registerPartner(kind, id, name.trim());
    target.searchParams.set("result", "registered");
  } catch {
    target.searchParams.set("result", "error");
    target.searchParams.set("registrationId", id);
  }
  return NextResponse.redirect(target, 303);
}
