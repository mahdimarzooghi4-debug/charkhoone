import {NextRequest,NextResponse} from "next/server";
import {bankReadContext} from "../../../bankReadContext";
import {bankPlanAuthoringWebEnabled,isBankPlanId,parseBankPlanForm,mutateBankPlan} from "@/lib/bankPlanAuthoring";

export async function POST(request:NextRequest,{params}:{params:Promise<{kind:string;id:string}>}){
  const {kind,id}=await params;
  if(kind!=="bank"||!isBankPlanId(id)||!bankPlanAuthoringWebEnabled())return new NextResponse(null,{status:404});
  const configured=process.env.CHARKHOONE_BANK_PLAN_AUTHORING_ORIGIN;
  let origin:URL;
  try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
  if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
  if(!(request.headers.get("content-type")??"").startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:415});
  let form:FormData;
  try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const mutation=parseBankPlanForm(form);
  if(!mutation)return new NextResponse(null,{status:400});
  const result=await mutateBankPlan(await bankReadContext(),id,mutation);
  return NextResponse.redirect(new URL("/partner/bank/"+id+"/plan-authoring?result="+(result?"saved":"error")+(result&&mutation.action!=="publish"?"&draft="+mutation.id:""),origin),303);
}
