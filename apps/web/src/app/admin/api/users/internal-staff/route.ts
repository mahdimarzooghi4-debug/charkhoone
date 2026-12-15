import { NextRequest, NextResponse } from "next/server";
import { isUuid } from "@/lib/adminPartnerPeople";
import { internalStaffWebEnabled, mutateInternalStaff, operationWebEnabled, isOperationKey, setOperationGrant, type InternalStaffAction } from "@/lib/adminInternalStaff";

const actions = ["nominate","cancel","grant","revoke","change","operation"];
export async function POST(request: NextRequest) {
  const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin:URL;
  try { origin=new URL(configured??""); } catch { return new NextResponse(null,{status:503}); }
  if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
  if(!internalStaffWebEnabled())return new NextResponse(null,{status:404});
  let form:FormData;
  try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const action=form.get("action"),id=form.get("id"),userId=form.get("userId");
  if(typeof action!=="string"||!actions.includes(action)||!isUuid(id))return new NextResponse(null,{status:400});
  if(action==="operation"){
    if(!operationWebEnabled())return new NextResponse(null,{status:404});
    const allowedFields=new Set(["action","id","capability","expectedRevision","allowed"]);
    if([...form.keys()].some(k=>!allowedFields.has(k)||form.getAll(k).length!==1))return new NextResponse(null,{status:400});
    const key=form.get("capability"),raw=form.get("expectedRevision"),allowed=form.get("allowed");
    const revision=typeof raw==="string"&&/^(0|[1-9][0-9]*)$/.test(raw)?Number(raw):NaN;
    if(!isOperationKey(key)||!Number.isSafeInteger(revision)||(allowed!=="true"&&allowed!=="false"))return new NextResponse(null,{status:400});
    const dest=new URL("/admin/users/internal-staff",origin);
    try{await setOperationGrant(id,key,revision,allowed==="true");dest.searchParams.set("result","saved");}
    catch{dest.searchParams.set("result","error");}
    return NextResponse.redirect(dest,303);
  }
  const fields=["canReadBanks","canReadOrganizations","canReadBrokerages"];
  const permissionAction=action==="grant"||action==="change";
  const allowed=new Set(["action","id",...(action==="nominate"?["userId"]:[]),...(permissionAction?fields:[]),...(action==="change"?["expectedRevision"]:[])]);
  const revision=form.get("expectedRevision");
  const expectedRevision=typeof revision==="string"&&/^[1-9][0-9]*$/.test(revision)?Number(revision):undefined;
  if([...form.keys()].some(k=>!allowed.has(k)||form.getAll(k).length!==1))return new NextResponse(null,{status:400});
  if(action==="nominate"&&!isUuid(userId))return new NextResponse(null,{status:400});
  if(permissionAction&&fields.some(k=>form.has(k)&&form.get(k)!=="true"))return new NextResponse(null,{status:400});
  const permissions={canReadBanks:form.get("canReadBanks")==="true",canReadOrganizations:form.get("canReadOrganizations")==="true",canReadBrokerages:form.get("canReadBrokerages")==="true"};
  if(permissionAction&&!Object.values(permissions).some(Boolean))return new NextResponse(null,{status:400});
  if(action==="change"&&(expectedRevision===undefined||!Number.isSafeInteger(expectedRevision)))return new NextResponse(null,{status:400});
  const dest=new URL("/admin/users/internal-staff",origin);
  try{
    await mutateInternalStaff(id,action as InternalStaffAction,isUuid(userId)?userId:undefined,permissionAction?permissions:undefined,expectedRevision);
    dest.searchParams.set("result","saved");
  }catch{
    dest.searchParams.set("result","error");
    if(action==="nominate")dest.searchParams.set("nominationId",id);
  }
  return NextResponse.redirect(dest,303);
}
