import {NextRequest,NextResponse} from "next/server";
import {organizationContext} from "../../../organizationContext";
import {beneficiaryWebEnabled,parseBeneficiaryForm,mutateBeneficiaryRoster,parseBulkBeneficiaries,bulkBeneficiaryRoster} from "@/lib/organizationBeneficiaryRoster";
import {isStaffNominationId} from "@/lib/partnerStaffNominations";

export async function POST(request:NextRequest,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 if(kind!=="organization"||!isStaffNominationId(id)||!beneficiaryWebEnabled()||process.env.CHARKHOONE_ORGANIZATION_EMPLOYEE_WEB_ENABLED!=="true"||process.env.CHARKHOONE_EMPLOYEE_ROSTER_REGISTER_WEB_ENABLED!=="true")return new NextResponse(null,{status:404});
 const configured=process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:415});
 const length=Number(request.headers.get("content-length")??"0");if(!Number.isFinite(length)||length>1048576)return new NextResponse(null,{status:413});
 const target=new URL("/partner/organization/"+id+"/employee",origin);
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 let saved=false;
 if(form.get("action")==="bulk"){
  const allowed=["action","nationalIds","confirm"];const valid=form.get("confirm")==="true"&&allowed.every(k=>form.getAll(k).length===1)&&[...form.keys()].every(k=>allowed.includes(k));
  const parsed=valid?parseBulkBeneficiaries(form.get("nationalIds")):null;
  if(parsed&&!parsed.tooMany&&!parsed.invalidRows.length&&parsed.members.length)saved=!!await bulkBeneficiaryRoster(await organizationContext(),id,parsed.members,fetch,true);
 }else{
  const input=parseBeneficiaryForm(form);
  if(input?.action==="add")saved=await mutateBeneficiaryRoster(await organizationContext(),id,input,fetch,true);
 }
 target.searchParams.set("rosterResult",saved?"saved":"error");
 const response=NextResponse.redirect(target,303);response.headers.set("Cache-Control","private, no-store");return response;
}
