import {NextRequest,NextResponse} from "next/server";
import {organizationPaymentEvidenceGrantWebEnabled,mutateOrganizationPaymentEvidenceGrant} from "@/lib/adminOrganizationPaymentEvidence";
import {isUuid} from "@/lib/adminPartnerPeople";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
export async function POST(request:NextRequest){
  const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin:URL;
  try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
  if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
  if(!organizationPaymentEvidenceGrantWebEnabled()||(await readAdminPanelAccess()).mode!=="admin")return new NextResponse(null,{status:404});
  let form:FormData;
  try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const keys=["partner","nomination","action","confirm"];
  if([...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1)||keys.some(k=>!form.has(k)))return new NextResponse(null,{status:400});
  const partner=form.get("partner"),nomination=form.get("nomination"),action=form.get("action");
  if(!isUuid(partner)||!isUuid(nomination)||(action!=="grant"&&action!=="revoke")||form.get("confirm")!=="true")return new NextResponse(null,{status:400});
  const target=new URL("/admin/partners/organization-payment-evidence",origin);target.searchParams.set("partner",partner);
  try{await mutateOrganizationPaymentEvidenceGrant(partner,nomination,action==="revoke");target.searchParams.set("result","saved");}
  catch{target.searchParams.set("result","error");}
  return NextResponse.redirect(target,303);
}
