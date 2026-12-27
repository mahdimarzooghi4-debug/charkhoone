import {NextRequest,NextResponse} from "next/server";
import {parseStructuredRequestForm} from "@/lib/structuredCollectionData";
import {tenantStructuredWebEnabled,structuredCollectionOrigin,requestTenantStructuredCollection} from "@/lib/structuredCollectionApi";
const reject=(status:number)=>new NextResponse(null,{status,headers:{"Cache-Control":"private, no-store"}});
export async function POST(request:NextRequest){
  if(!tenantStructuredWebEnabled())return reject(404);
  const origin=structuredCollectionOrigin();if(!origin)return reject(503);
  if(request.headers.get("origin")!==origin)return reject(403);
  const length=Number(request.headers.get("content-length"));if(!Number.isSafeInteger(length)||length<1||length>4096)return reject(413);
  if(request.headers.get("content-type")?.split(";",1)[0]!=="application/x-www-form-urlencoded")return reject(415);
  let form:FormData;try{form=await request.formData();}catch{return reject(400);}
  const input=parseStructuredRequestForm(form,true);if(!input?.scopeId)return reject(400);
  const outcome=await requestTenantStructuredCollection(input.scopeId,input.month);
  if(outcome==="not_available")return reject(404);
  const target=new URL("/user/receive-pay",origin);target.searchParams.set("contractId",input.scopeId);
  target.searchParams.set("collectionMonth",String(input.month));target.searchParams.set("collectionResult",outcome);
  const response=NextResponse.redirect(target,303);response.headers.set("Cache-Control","private, no-store");return response;
}
