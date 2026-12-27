import { NextRequest, NextResponse } from "next/server";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { pilotApiRequest } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import { canonicalStaffMobile, isProvisioningCategory, provisioningEnabled, scopedStaffProvisioningEnabled, readProvisioning } from "@/lib/adminAccountProvisioning";

export async function POST(request: NextRequest) {
  const configured = process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin: URL;
  try { origin = new URL(configured ?? ""); } catch { return new NextResponse(null,{status:503}); }
  if (origin.protocol !== "https:" || origin.origin !== configured || request.headers.get("origin") !== origin.origin)
    return new NextResponse(null,{status:403});
  if (!provisioningEnabled()) return new NextResponse(null,{status:404});
  if ((await readAdminPanelAccess()).mode !== "admin") return new NextResponse(null,{status:403});
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null,{status:400}); }
  if (form.get("action") === "bind") {
    const id = form.get("id");
    if (!isUuid(id) || [...form.keys()].some(key => !["id","action"].includes(key) || form.getAll(key).length !== 1))
      return new NextResponse(null,{status:400});
    const target = new URL("/admin/users",origin);
    target.searchParams.set("provisioningId",id);
    try {
      const record = await readProvisioning(id);
      if (record.id === id && record.activationState === "activated" && record.accountState === "enabled" &&
          record.bindingAvailable === true && isUuid(record.subject))
        await pilotApiRequest(`/api/v1/admin/users/${record.subject}/internal-identity`, {method:"PUT"});
    } catch { /* No success assumption; GET on the result page confirms the binding. */ }
    return NextResponse.redirect(target,303);
  }
  if (form.get("action") === "activate") {
    const id = form.get("id");
    if (!isUuid(id) || [...form.keys()].some(key => !["id","action"].includes(key) || form.getAll(key).length !== 1))
      return new NextResponse(null,{status:400});
    const target = new URL("/admin/users",origin);
    target.searchParams.set("provisioningId",id);
    try { await pilotApiRequest(`/api/v1/admin/users/provisioning/${id}/activate`, {method:"POST"}); }
    catch { /* Read the durable state; never resend an uncertain activation. */ }
    return NextResponse.redirect(target,303);
  }
  const allowed = new Set(["id","category","partnerId","username","email","firstName","lastName","mobile"]);
  if ([...form.keys()].some(key => !allowed.has(key) || form.getAll(key).length !== 1 || typeof form.get(key) !== "string"))
    return new NextResponse(null,{status:400});
  const id = form.get("id"), category = form.get("category"), partner = form.get("partnerId");
  if (!isUuid(id) || !isProvisioningCategory(category) ||
      (category === "internal-staff" ? partner !== null : !isUuid(partner)))
    return new NextResponse(null,{status:400});
  if ((category === "bank-staff" || category === "organization-staff") && !scopedStaffProvisioningEnabled()) return new NextResponse(null,{status:404});
  const read = (key: string) => {
    const value = form.get(key);
    return typeof value === "string" ? value.trim() : "";
  };
  const mobile = canonicalStaffMobile(form.get("mobile"));
  if (!mobile || !/^[A-Za-z0-9._@+\-]{3,120}$/.test(read("username")) || read("email").length > 254 ||
      read("firstName").length > 100 || read("lastName").length > 100) return new NextResponse(null,{status:400});
  const target = new URL("/admin/users",origin);
  target.searchParams.set("provisioningId",id);
  try {
    await pilotApiRequest(`/api/v1/admin/users/provisioning/${id}`, {
      method:"PUT", headers:{"content-type":"application/json"},
      body: JSON.stringify({category,partnerId:partner,username:read("username"),mobile,email:read("email")||null,
        firstName:read("firstName")||null,lastName:read("lastName")||null})
    });
  } catch { /* The GET of the durable request is authoritative, not the POST response or a URL flag. */ }
  return NextResponse.redirect(target,303);
}
