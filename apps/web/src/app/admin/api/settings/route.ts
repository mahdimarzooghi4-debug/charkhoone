import {NextRequest,NextResponse} from "next/server";
import {isAdminPreviewMode,pilotApiRequest} from "@/lib/pilotOperations";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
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
  const schemas:Record<string,string[]>={calculator:["revision","minDepositRial","maxDepositRial","minRentRial","maxRentRial","conversionRatio"],general:["revision","name","supportEmail","supportPhone","acceptNewCases","acceptNewRegistration","maintenance","maintenanceMessage"],website:["revision","heroTitle","heroBody","audienceTitle","processTitle","benefitsTitle","ctaTitle","address"],publish:["draftRevision","liveRevision"]};
  if(typeof action!=="string"||!Object.hasOwn(schemas,action))return new NextResponse(null,{status:400});
  const names=schemas[action];
  if([...form.keys()].some(k=>k!=="action"&&!names.includes(k))||["action",...names].some(k=>form.getAll(k).length!==1||typeof form.get(k)!=="string"))return new NextResponse(null,{status:400});
  const v=Object.fromEntries(names.map(k=>[k,String(form.get(k)).trim()]));
  const rev=(key:string)=>/^[1-9][0-9]{0,8}$/.test(v[key])?Number(v[key]):null;
  let path:string,method:string,body:unknown;
  if(action==="publish"){if(!rev("draftRevision")||!rev("liveRevision"))return new NextResponse(null,{status:400});path="website/publish";method="POST";body={draftRevision:rev("draftRevision"),liveRevision:rev("liveRevision")};}
  else if(action==="calculator"){
    const keys=["minDepositRial","maxDepositRial","minRentRial","maxRentRial"];
    if(!rev("revision")||keys.some(k=>!/^\d{1,16}$/.test(v[k])||Number(v[k])>1e15)||!/^\d(\.\d{1,6})?$/.test(v.conversionRatio))return new NextResponse(null,{status:400});
    path="calculator-policy";method="PUT";body={revision:rev("revision"),value:Object.fromEntries([...keys,"conversionRatio"].map(k=>[k,Number(v[k])]))};
  }
  else if(action==="general"){
    if(!rev("revision")||["acceptNewCases","acceptNewRegistration","maintenance"].some(k=>!["true","false"].includes(v[k])))return new NextResponse(null,{status:400});
    path="general";method="PUT";body={revision:rev("revision"),value:{name:v.name,supportEmail:v.supportEmail,supportPhone:v.supportPhone,maintenanceMessage:v.maintenanceMessage,acceptNewCases:v.acceptNewCases==="true",acceptNewRegistration:v.acceptNewRegistration==="true",maintenance:v.maintenance==="true"}};
  }else{if(!rev("revision"))return new NextResponse(null,{status:400});const {revision:_,...content}=v;path="website";method="PUT";body={revision:rev("revision"),value:content};}
  const redirect=new URL(action==="calculator"?"/admin/settings/calculator":action==="general"?"/admin/settings":"/admin/settings/website",origin);
  try{await pilotApiRequest(`/api/v1/pilot/settings/${path}`,{method,headers:{"content-type":"application/json"},body:JSON.stringify(body),signal:AbortSignal.timeout(12000)});redirect.searchParams.set("result","saved");}
  catch{redirect.searchParams.set("result","error");}
  return NextResponse.redirect(redirect,303);
}
