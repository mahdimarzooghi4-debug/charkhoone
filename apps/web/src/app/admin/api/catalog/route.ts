import {NextRequest,NextResponse} from "next/server";
import {isAdminPreviewMode,pilotApiRequest} from "@/lib/pilotOperations";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";

const schemas:Record<string,string[]> = {
  draft:["id","bankDirectoryId","title","interestTerms"],
  edit:["id","title","interestTerms","expectedTitle","expectedTerms"],
  publish:["id","approvalReference","expectedTitle","expectedTerms"],
  member:["id","revision","name","uses","capRial","feeRial"],
  status:["id","revision","status"],
};
const uuid=/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
export async function POST(request:NextRequest){
  const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
  let origin:URL;
  try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
  if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
  if(isAdminPreviewMode())return new NextResponse(null,{status:404});
  if((await readAdminPanelAccess()).mode!=="admin")return new NextResponse(null,{status:403});
  let form:FormData;
  try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
  const action=form.get("action");
  if(typeof action!=="string"||!Object.hasOwn(schemas,action))return new NextResponse(null,{status:400});
  const fields=schemas[action];
  if([...form.keys()].some(k=>k!=="action"&&!fields.includes(k))||["action",...fields].some(k=>form.getAll(k).length!==1||typeof form.get(k)!=="string"))
    return new NextResponse(null,{status:400});
  const v=Object.fromEntries(fields.map(k=>[k,String(form.get(k))]));
  if(!uuid.test(v.id))return new NextResponse(null,{status:400});
  if(action==="draft"&&!uuid.test(v.bankDirectoryId))return new NextResponse(null,{status:400});
  if(action==="member"||action==="status"){
    if(!/^[0-9]{1,9}$/.test(v.revision))return new NextResponse(null,{status:400});
    if(action==="member"&&(!/^[0-9]{1,3}$/.test(v.uses)||!/^\d{1,18}$/.test(v.capRial)||!/^\d{1,18}$/.test(v.feeRial)))return new NextResponse(null,{status:400});
    if(action==="status"&&!["Published","Suspended","Deleted"].includes(v.status))return new NextResponse(null,{status:400});
  }
  const redirect=new URL(action==="member"||action==="status"?"/admin/settings/membership-plans":"/admin/settings/financial-products",origin);
  let method="POST",path:string,body:unknown;
  if(action==="draft"){path="financial-products/draft";body=v;}
  else if(action==="edit"){path=`financial-products/draft/${v.id}`;method="PUT";const {id:_,...rest}=v;body=rest;}
  else if(action==="publish"){path="financial-products/publish";body=v;}
  else if(action==="member"){path="membership-plans/save";body={...v,revision:Number(v.revision),uses:Number(v.uses)};}
  else{path="membership-plans/status";body={...v,revision:Number(v.revision)};}
  try{await pilotApiRequest(`/api/v1/pilot/settings/${path}`,{method,headers:{"content-type":"application/json"},body:JSON.stringify(body),signal:AbortSignal.timeout(12000)});redirect.searchParams.set("result","saved");}
  catch{redirect.searchParams.set("result","error");}
  if(action==="edit"||action==="draft")redirect.searchParams.set("review",v.id);
  return NextResponse.redirect(redirect,303);
}
