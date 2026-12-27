import {NextRequest,NextResponse} from "next/server";
import {parseBoundContributionForm} from "@/lib/boundContributionData";
import {adminBoundContributionEnabled,boundContributionOrigin,requestAdminBoundContribution} from "@/lib/boundContributionApi";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {structuredCollectionId} from "@/lib/structuredCollectionData";
const reject=(status:number)=>new NextResponse(null,{status,headers:{"Cache-Control":"private, no-store"}});
export async function POST(request:NextRequest,{params}:{params:Promise<{id:string}>}){
 if(!adminBoundContributionEnabled()||(await readAdminPanelAccess()).mode!=="admin")return reject(404);
 const origin=boundContributionOrigin();if(!origin)return reject(503);
 if(request.headers.get("origin")!==origin)return reject(403);
 const {id}=await params;if(!structuredCollectionId(id))return reject(404);
 const length=Number(request.headers.get("content-length"));if(!Number.isSafeInteger(length)||length<1||length>4096)return reject(413);
 if(request.headers.get("content-type")?.split(";",1)[0]!=="application/x-www-form-urlencoded")return reject(415);
 let form:FormData;try{form=await request.formData();}catch{return reject(400);}
 const input=parseBoundContributionForm(form,false);if(!input)return reject(400);
 const result=await requestAdminBoundContribution(id,input.contractId,input.allocationId);
 if(result==="not_available")return reject(404);
 const target=new URL("/admin/cases/"+id.toLowerCase(),origin);target.searchParams.set("boundPlacementResult",result);
 const response=NextResponse.redirect(target,303);response.headers.set("Cache-Control","private, no-store");return response;
}
