import {NextRequest,NextResponse} from "next/server";
import {isAdminPreviewMode,pilotApiRequest} from "@/lib/pilotOperations";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {brokerageId} from "@/lib/brokeragePortalData";
import {parsePlatformRevenueForm,platformRevenueWebEnabled} from "@/lib/brokeragePlatformRevenue";
export async function POST(request:NextRequest){
 const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;
 let origin:URL;try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 if(!platformRevenueWebEnabled()||isAdminPreviewMode()||(await readAdminPanelAccess()).mode!=="admin")return new NextResponse(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new NextResponse(null,{status:400});
 const f=await request.formData().catch(()=>null);
 if(!f||f.getAll("partner").length!==1||!brokerageId(f.get("partner")))return new NextResponse(null,{status:400});
 const partner=String(f.get("partner"));f.delete("partner");const input=parsePlatformRevenueForm(f);
 if(!input)return new NextResponse(null,{status:400});
 const target=new URL("/admin/partners/brokerage-resources",origin);target.searchParams.set("partner",partner);
 try{const r=await pilotApiRequest<{id:string}>("/api/v1/admin/brokerages/"+partner+"/platform-revenue",{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify(input)});target.searchParams.set("shareResult",r.id===input.id?"saved":"error");}
 catch{target.searchParams.set("shareResult","error");}
 const response=NextResponse.redirect(target,303);response.headers.set("cache-control","private, no-store");return response;
}
