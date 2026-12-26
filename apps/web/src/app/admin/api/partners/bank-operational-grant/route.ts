import { NextRequest, NextResponse } from "next/server";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isUuid } from "@/lib/adminPartnerPeople";
import { isBankOperationalCapability, bankOperationalGrantEnabled, mutateBankOperationalGrant } from "@/lib/bankOperationalGrant";

export async function POST(request:NextRequest) {
  const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin:URL;
  try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
  if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
  if((await readAdminPanelAccess()).mode!=="admin")return new NextResponse(null,{status:403});
  let form:FormData;
  try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const keys=["partner","nominationId","capability","operation","confirm"];
  if([...form.keys()].some(key=>!keys.includes(key))||keys.some(key=>form.getAll(key).length!==1)) return new NextResponse(null,{status:400});
  const partner=form.get("partner"),nomination=form.get("nominationId"),capability=form.get("capability"),operation=form.get("operation");
  if(!isUuid(partner)||!isUuid(nomination)||!isBankOperationalCapability(capability)||(operation!=="grant"&&operation!=="revoke"))return new NextResponse(null,{status:400});
  if(form.get("confirm")!=="true")return new NextResponse(null,{status:403});
  if(!bankOperationalGrantEnabled(capability))return new NextResponse(null,{status:404});
  const target=new URL("/admin/partners/people",origin);
  target.searchParams.set("kind","banks");target.searchParams.set("partner",partner);
  try { await mutateBankOperationalGrant(partner,nomination,capability,operation==="revoke");target.searchParams.set("result","saved"); }
  catch { target.searchParams.set("result","error"); }
  return NextResponse.redirect(target,303);
}
