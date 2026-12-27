import {NextRequest,NextResponse} from "next/server";
import {organizationContext} from "../../../organizationContext";
import {organizationPaymentWebEnabled,parseOrganizationPaymentForm,submitOrganizationPaymentEvidence} from "@/lib/organizationPaymentEvidence";
import {isStaffNominationId} from "@/lib/partnerStaffNominations";

export async function POST(request:NextRequest,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 if(kind!=="organization"||!isStaffNominationId(id)||!organizationPaymentWebEnabled())return new NextResponse(null,{status:404});
 const configured=process.env.CHARKHOONE_ORGANIZATION_PAYMENT_EVIDENCE_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("multipart/form-data;"))return new NextResponse(null,{status:415});
 const length=Number(request.headers.get("content-length"));if(!Number.isSafeInteger(length)||length<=0||length>2120000)return new NextResponse(null,{status:413});
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const input=parseOrganizationPaymentForm(form);
 const ok=input?await submitOrganizationPaymentEvidence(await organizationContext(),id,input):false;
 const target=new URL("/partner/organization/"+id+"/payments",origin);
 target.searchParams.set("paymentResult",ok?"recorded":"error");
 if(input)target.searchParams.set(ok?"recordedId":"requestId",input.id);
 const response=NextResponse.redirect(target,303);response.headers.set("Cache-Control","private, no-store");return response;
}
