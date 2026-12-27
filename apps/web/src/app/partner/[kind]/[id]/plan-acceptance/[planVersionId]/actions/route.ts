import {NextRequest,NextResponse} from "next/server";
import {organizationContext} from "../../../../organizationContext";
import {organizationPlanAcceptanceEnabled,parseOrganizationAcceptanceForm,mutateOrganizationPlanAcceptance} from "@/lib/organizationPlanAcceptance";
import {isStaffNominationId} from "@/lib/partnerStaffNominations";
export async function POST(request:NextRequest,{params}:{params:Promise<{kind:string;id:string;planVersionId:string}>}){
 const {kind,id,planVersionId}=await params;
 if(kind!=="organization"||!isStaffNominationId(id)||!isStaffNominationId(planVersionId)||!organizationPlanAcceptanceEnabled())return new NextResponse(null,{status:404});
 const configured=process.env.CHARKHOONE_ORGANIZATION_PLAN_ACCEPTANCE_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!(request.headers.get("content-type")??"").startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:415});
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const mutation=parseOrganizationAcceptanceForm(form);if(!mutation)return new NextResponse(null,{status:400});
 const ok=await mutateOrganizationPlanAcceptance(await organizationContext(),id,planVersionId,mutation);
 return NextResponse.redirect(new URL("/partner/organization/"+id+"/plan-acceptance/"+planVersionId+"?result="+(ok?"saved":"error"),origin),303);
}
