import { NextRequest,NextResponse } from "next/server";
import { brokerageId } from "@/lib/brokeragePortalData";
import { parseProfitMutation } from "@/lib/brokerageProfitData";
import { BROKERAGE_PROFIT_ORIGIN,brokerageProfitWebEnabled,submitProfit } from "../../profitApi";

export async function POST(request:NextRequest,{params}:{params:Promise<{id:string}>}){
  const {id}=await params;
  if(!brokerageId(id)||!brokerageProfitWebEnabled())return new NextResponse(null,{status:404});
  if(request.headers.get("origin")!==BROKERAGE_PROFIT_ORIGIN)return new NextResponse(null,{status:403});
  const length=Number(request.headers.get("content-length"));
  if(!Number.isSafeInteger(length)||length<1||length>4096)return new NextResponse(null,{status:413});
  if(request.headers.get("content-type")?.split(";",1)[0]!=="application/x-www-form-urlencoded")return new NextResponse(null,{status:415});
  let form:FormData;
  try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const mutation=parseProfitMutation(form);
  if(!mutation)return new NextResponse(null,{status:400});
  const target=new URL("/partner/brokerage/"+id.toLowerCase()+"/agreements",BROKERAGE_PROFIT_ORIGIN);
  const ok=await submitProfit(id,mutation);
  target.searchParams.set("result",ok?"submitted":"error");
  target.searchParams.set("reportId",mutation.action==="report"?mutation.input.id:mutation.reportId);
  if(!ok&&mutation.action==="report")target.searchParams.set("requestId",mutation.input.id);
  return NextResponse.redirect(target,303);
}
