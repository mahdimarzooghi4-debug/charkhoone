import {NextRequest,NextResponse} from "next/server";
import {bankBrokerageRelationshipWebEnabled,mutateBankBrokerageRelationship} from "@/lib/adminBankPlanAuthoring";
import {isUuid} from "@/lib/adminPartnerPeople";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
export async function POST(request:NextRequest){
 const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
 let origin:URL;
 try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!bankBrokerageRelationshipWebEnabled()||(await readAdminPanelAccess()).mode!=="admin")return new NextResponse(null,{status:404});
 if(!(request.headers.get("content-type")??"").startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:415});
 const length=Number(request.headers.get("content-length")??0);
 if(!Number.isFinite(length)||length>2048)return new NextResponse(null,{status:400});
 let form:FormData;
 try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const keys=["partner","relationship","brokerage","action","confirm","page"];
 if([...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1)||keys.some(k=>!form.has(k)))return new NextResponse(null,{status:400});
 const partner=form.get("partner"),relationship=form.get("relationship"),brokerage=form.get("brokerage"),action=form.get("action"),page=form.get("page");
 if(!isUuid(partner)||!isUuid(relationship)||!isUuid(brokerage)||(action!=="grant"&&action!=="revoke")||form.get("confirm")!=="true"||typeof page!=="string"||!/^\d{1,5}$/.test(page)||Number(page)<1||Number(page)>10000)
   return new NextResponse(null,{status:400});
 const target=new URL("/admin/partners/bank-plan-authoring",origin);target.searchParams.set("partner",partner);target.searchParams.set("brokeragePage",page);
 try{await mutateBankBrokerageRelationship(partner,relationship,brokerage,action==="revoke");target.searchParams.set("relationshipResult","saved");}
 catch{target.searchParams.set("relationshipResult","error");}
 return NextResponse.redirect(target,303);
}
