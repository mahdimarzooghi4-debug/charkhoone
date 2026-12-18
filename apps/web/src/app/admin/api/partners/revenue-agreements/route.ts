import { NextRequest, NextResponse } from "next/server";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";

const uuid=/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const isoDate=/^\d{4}-\d{2}-\d{2}$/;
export async function POST(request:NextRequest){
 const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
 let origin:URL;
 try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(isAdminPreviewMode()||(await readAdminPanelAccess()).mode!=="admin")return new NextResponse(null,{status:403});
 let form:FormData;
 try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const fields=["kind","partnerId","id","contractReference","ratePercent","startsOn","endsOn"];
 if([...form.keys()].some(k=>!fields.includes(k))||fields.some(k=>form.getAll(k).length!==1||typeof form.get(k)!=="string"))return new NextResponse(null,{status:400});
 const v=Object.fromEntries(fields.map(k=>[k,String(form.get(k)).trim()]));
 const rate=v.ratePercent.replace(/[۰-۹]/g,c=>String("۰۱۲۳۴۵۶۷۸۹".indexOf(c))).replace(/[٠-٩]/g,c=>String("٠١٢٣٤٥٦٧٨٩".indexOf(c))).replace("٫",".");
 if(!["banks","brokerages"].includes(v.kind)||!uuid.test(v.partnerId)||!uuid.test(v.id)||!v.contractReference||v.contractReference.length>120||!/^\d{1,3}(\.\d{1,4})?$/.test(rate)||Number(rate)>100||!isoDate.test(v.startsOn)||(v.endsOn&&!isoDate.test(v.endsOn)))return new NextResponse(null,{status:400});
 const target=new URL("/admin/partners/revenue-agreements",origin);
 target.searchParams.set("kind",v.kind);target.searchParams.set("partner",v.partnerId);
 try{
   await pilotApiRequest(`/api/v1/pilot/settings/revenue-agreements/${v.kind}/${v.partnerId}`,{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify({id:v.id,contractReference:v.contractReference,ratePercent:rate,startsOn:v.startsOn,endsOn:v.endsOn||null})});
   target.searchParams.set("result","saved");
 }catch{target.searchParams.set("result","error");}
 return NextResponse.redirect(target,303);
}
