import { NextRequest, NextResponse } from "next/server";
import { bankGrantOperation } from "@/lib/bankAdminGrantData";
import { isPeopleKind,bankGrantWebEnabled,organizationGrantWebEnabled,organizationBeneficiaryGrantWebEnabled, isUuid, mutatePeople, peopleWebEnabled, type PeopleAction } from "@/lib/adminPartnerPeople";

const actions: readonly string[] = ["manager-nominate","manager-cancel","staff-nominate","staff-cancel","grant","revoke","bank-summary-grant","bank-summary-revoke","bank-requests-grant","bank-requests-revoke","organization-read-grant","organization-read-revoke","organization-beneficiary-grant","organization-beneficiary-revoke"];
export async function POST(request: NextRequest) {
  const configured = process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin: URL;
  try { origin = new URL(configured ?? ""); } catch { return new NextResponse(null,{status:503}); }
  if (origin.protocol !== "https:" || origin.origin !== configured || request.headers.get("origin") !== origin.origin)
    return new NextResponse(null,{status:403});
  if (!peopleWebEnabled()) return new NextResponse(null,{status:404});
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null,{status:400}); }
  const kind = form.get("kind"), partner = form.get("partner"), nominationId = form.get("nominationId"), action = form.get("action");
  if (!isPeopleKind(kind) || !isUuid(partner) || !isUuid(nominationId) || typeof action !== "string" || !actions.includes(action))
    return new NextResponse(null,{status:400});
  const bankOp=bankGrantOperation(action);
  if(bankOp && (kind!=="banks"||!bankGrantWebEnabled()||form.get("confirm")!=="true"))return new NextResponse(null,{status:403});
  const beneficiaryOp=action==="organization-beneficiary-grant"||action==="organization-beneficiary-revoke";
  const orgOp=beneficiaryOp||action==="organization-read-grant"||action==="organization-read-revoke";
  if(orgOp&&(kind!=="organizations"||!(beneficiaryOp?organizationBeneficiaryGrantWebEnabled():organizationGrantWebEnabled())||form.get("confirm")!=="true"))return new NextResponse(null,{status:403});
  const nominate = action === "manager-nominate" || action === "staff-nominate";
  const grant = action === "grant";
  const fields = ["canList","canNominate","canCancel"];
  const allowed = new Set(["kind","partner","nominationId","action",...(nominate ? ["userId"] : []),...(grant ? fields : []),...(bankOp||orgOp ? ["confirm"] : [])]);
  if ([...form.keys()].some(key => !allowed.has(key) || form.getAll(key).length !== 1))
    return new NextResponse(null,{status:400});
  const userId = form.get("userId");
  if (nominate && !isUuid(userId)) return new NextResponse(null,{status:400});
  if (grant && fields.some(key => form.has(key) && form.get(key) !== "true")) return new NextResponse(null,{status:400});
  const permissions = { canList:form.get("canList")==="true",canNominate:form.get("canNominate")==="true",canCancel:form.get("canCancel")==="true" };
  if (grant && !Object.values(permissions).some(Boolean)) return new NextResponse(null,{status:400});
  const target = new URL("/admin/partners/people",origin);
  target.searchParams.set("kind",kind); target.searchParams.set("partner",partner);
  try {
    await mutatePeople(kind,partner,nominationId,action as PeopleAction,isUuid(userId)?userId:undefined,grant?permissions:undefined);
    target.searchParams.set("result","saved");
  } catch {
    target.searchParams.set("result","error");
    if (nominate) { target.searchParams.set("nominationId",nominationId); target.searchParams.set("retryAction",action); }
  }
  return NextResponse.redirect(target,303);
}
