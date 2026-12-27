import { NextRequest,NextResponse } from "next/server";
import { isAdminPreviewMode,pilotApiRequest } from "@/lib/pilotOperations";
import { documentaryId,documentaryDigits } from "@/lib/brokerageDocumentaryData";
export async function POST(request:NextRequest){
 const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==configured)return new NextResponse(null,{status:403});
 if(isAdminPreviewMode()||process.env.CHARKHOONE_ADMIN_BROKERAGE_DOCUMENTARY_ENABLED!=="true")return new NextResponse(null,{status:404});
 const size=Number(request.headers.get("content-length"));if(!Number.isSafeInteger(size)||size<=0||size>16000)return new NextResponse(null,{status:413});
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const get=(k:string)=>{const v=form.get(k);return typeof v==="string"?v.trim():"";};
 const partner=get("partner"),manager=get("manager"),id=get("id"),action=get("action");
 if(![partner,manager,id].every(documentaryId)||!["grant","revoke"].includes(action)||get("confirm")!=="yes")return new NextResponse(null,{status:400});
 const keys=["partner","manager","id","action","confirm",...(action==="grant"?["issuerBankId","counterpartyBankId","payId","maxAmountRial","authorizationReference"]:[])];
 if(keys.some(k=>form.getAll(k).length!==1)||[...form.keys()].some(k=>!keys.includes(k)&&!(action==="grant"&&k==="direction")))return new NextResponse(null,{status:400});
 const target=new URL("/admin/partners/brokerage-evidence",origin);target.searchParams.set("partner",partner);target.searchParams.set("manager",manager);
 const base="/api/v1/pilot/brokerage-documentary/"+partner+"/managers/"+manager+"/grants";
 try{
  if(action==="grant"){const issuerBankId=get("issuerBankId"),counterpartyBankId=get("counterpartyBankId"),payId=get("payId"),directions=form.getAll("direction");
   if(!documentaryId(issuerBankId)||!documentaryId(counterpartyBankId)||!documentaryId(payId)||payId===id||directions.length<1||directions.length>2||new Set(directions).size!==directions.length||directions.some(d=>d!=="receive"&&d!=="pay"))throw new Error("Invalid scope");
   const grants=directions.map(direction=>({id:direction==="pay"?payId:id,issuerBankId,counterpartyBankId,direction,maxAmountRial:documentaryDigits(get("maxAmountRial")).replace("٫","."),authorizationReference:get("authorizationReference")}));
   await pilotApiRequest<void>(base+"/batch",{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify(grants)});
  }else await pilotApiRequest<void>(base+"/"+id+"/revoke",{method:"POST"});
  target.searchParams.set("result","saved");
 }catch{target.searchParams.set("result","error");}
 return NextResponse.redirect(target,303);
}
