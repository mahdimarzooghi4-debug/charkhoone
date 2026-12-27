import { NextRequest,NextResponse } from "next/server";
import { documentaryRequest } from "../../documentaryApi";
import { documentaryId,documentaryDigits } from "@/lib/brokerageDocumentaryData";
const keys=["id","grantId","bankReference","amountRial","paidAtLocal","method","reason","receipt","confirm"];
export async function POST(request:NextRequest,{params}:{params:Promise<{id:string}>}){
 const {id}=await params;
 if(!documentaryId(id)||process.env.CHARKHOONE_BROKERAGE_DOCUMENTARY_WEB_ENABLED!=="true")return new NextResponse(null,{status:404});
 const configured=process.env.CHARKHOONE_BROKERAGE_DOCUMENTARY_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==configured)return new NextResponse(null,{status:403});
 const n=Number(request.headers.get("content-length"));if(!Number.isSafeInteger(n)||n<=0||n>2120000)return new NextResponse(null,{status:413});
 let data:FormData;try{data=await request.formData();}catch{return new NextResponse(null,{status:400});}
 if(keys.some(k=>data.getAll(k).length!==1)||[...data.keys()].some(k=>!keys.includes(k)))return new NextResponse(null,{status:400});
 const get=(k:string)=>{const v=data.get(k);return typeof v==="string"?v.trim():"";};
 const submitId=get("id"),grantId=get("grantId");
 if(!documentaryId(submitId)||!documentaryId(grantId)||get("confirm")!=="yes")return new NextResponse(null,{status:400});
 const target=new URL("/partner/brokerage/"+id+"/receive-transfer",origin);target.searchParams.set("requestId",submitId);
 const receipt=data.get("receipt");
 if(!(receipt instanceof File)||receipt.size<1||receipt.size>2*1024*1024){target.searchParams.set("result","error");return NextResponse.redirect(target,303);}
 const result=await documentaryRequest(id,1,{id:submitId,grantId,bankReference:documentaryDigits(get("bankReference")),amountRial:documentaryDigits(get("amountRial")).replace("٫","."),paidAtLocal:get("paidAtLocal"),method:get("method"),reason:get("reason"),receiptBase64:Buffer.from(await receipt.arrayBuffer()).toString("base64")});
 if(result&&"recorded" in result){
  target.searchParams.delete("requestId");target.searchParams.set("recordedId",submitId);target.searchParams.set("result","recorded");
 }else target.searchParams.set("result","error");
 return NextResponse.redirect(target,303);
}
