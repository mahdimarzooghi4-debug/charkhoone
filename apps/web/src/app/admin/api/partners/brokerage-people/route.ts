import { NextRequest, NextResponse } from "next/server";
import { brokerageAction, brokeragePeopleEnabled, type BrokerageAction } from "@/lib/adminBrokeragePeople";
import { isUuid } from "@/lib/adminPartnerPeople";
export async function POST(request:NextRequest) {
  const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;let origin:URL;
  try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
  if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
  if(!brokeragePeopleEnabled())return new NextResponse(null,{status:404});
  let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const partner=form.get("partner"),action=form.get("action"),user=form.get("userId");
  if(!isUuid(partner)||typeof action!=="string"||!["prepare-manager","preclear","authorize","revoke","suspend"].includes(action))return new NextResponse(null,{status:400});
  const allowed=new Set(["partner","action",...(action==="suspend"?[]:["userId"])]);
  if([...form.keys()].some(k=>!allowed.has(k)||form.getAll(k).length!==1)||(action!=="suspend"&&!isUuid(user)))return new NextResponse(null,{status:400});
  const target=new URL("/admin/partners/brokerage-people",origin);target.searchParams.set("partner",partner);
  try{await brokerageAction(partner,action as BrokerageAction,isUuid(user)?user:undefined);target.searchParams.set("result","saved");}catch{target.searchParams.set("result","error");}
  return NextResponse.redirect(target,303);
}
