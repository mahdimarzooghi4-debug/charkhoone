import {NextRequest,NextResponse} from "next/server";
import {organizationContext} from "../../../organizationContext";
import {beneficiaryWebEnabled,parseBeneficiaryForm,mutateBeneficiaryRoster,parseBulkBeneficiaries,bulkBeneficiaryRoster} from "@/lib/organizationBeneficiaryRoster";
import {isStaffNominationId} from "@/lib/partnerStaffNominations";

export async function POST(request:NextRequest,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 if(kind!=="organization"||!isStaffNominationId(id)||!beneficiaryWebEnabled())return new NextResponse(null,{status:404});
 const configured=process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:415});
 const length=Number(request.headers.get("content-length")??"0");if(!Number.isFinite(length)||length>1048576)return new NextResponse(null,{status:413});
 const target=new URL("/partner/organization/"+id+"/personnel",origin);
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 if(form.get("action")==="bulk"){
  const allowed=["action","nationalIds","confirm"];const valid=form.get("confirm")==="true"&&allowed.every(k=>form.getAll(k).length===1)&&[...form.keys()].every(k=>allowed.includes(k));
  const parsed=valid?parseBulkBeneficiaries(form.get("nationalIds")):null;
  const result=parsed&&!parsed.tooMany&&!parsed.invalidRows.length&&parsed.members.length?await bulkBeneficiaryRoster(await organizationContext(),id,parsed.members):null;
  if(result){target.searchParams.set("rosterResult","bulkSaved");target.searchParams.set("added",String(result.added));target.searchParams.set("existing",String(result.existing));target.searchParams.set("duplicates",String(result.duplicates+parsed!.duplicateCount));}
  else target.searchParams.set("rosterResult","error");
  const response=NextResponse.redirect(target,303);response.headers.set("Cache-Control","private, no-store");return response;
 }
 const input=parseBeneficiaryForm(form);
 const ok=input?await mutateBeneficiaryRoster(await organizationContext(),id,input):false;
 target.searchParams.set("rosterResult",ok?"saved":"error");
 const response=NextResponse.redirect(target,303);response.headers.set("Cache-Control","private, no-store");return response;
}
