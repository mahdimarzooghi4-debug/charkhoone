import {NextRequest,NextResponse} from "next/server";
import {randomUUID} from "node:crypto";
import {organizationContext} from "../../../../organizationContext";
import {memberPlansEnabled,memberPlanRequest,parseMemberAssignmentForm} from "@/lib/organizationMemberPlans";
import {isStaffNominationId as idValid} from "@/lib/partnerStaffNominations";
export async function POST(request:NextRequest,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;if(kind!=="organization"||!idValid(id)||!memberPlansEnabled())return new NextResponse(null,{status:404});
 let origin:URL;try{origin=new URL(process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_ORIGIN??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_ORIGIN||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:415});
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const ctx=await organizationContext(),revoke=form.get("revoke");let success=false;
 if(idValid(revoke)&&form.get("confirm")==="yes"&&[...form.keys()].length===2&&form.getAll("revoke").length===1)success=await memberPlanRequest(ctx,id,"revoke",undefined,revoke)===true;
 else{const assignments=parseMemberAssignmentForm(form);if(assignments)success=await memberPlanRequest(ctx,id,"assign",{items:assignments.map(a=>({...a,id:randomUUID()})),confirm:true})===true;}
 const res=NextResponse.redirect(new URL("/partner/organization/"+id+"/personnel/member-plans?result="+(success?"saved":"error"),origin),303);res.headers.set("cache-control","private, no-store");return res;
}
