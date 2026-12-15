import { NextRequest, NextResponse } from "next/server";
import { pilotApiRequest } from "@/lib/pilotOperations";
import { isUuid, isPeopleKind, peopleWebEnabled } from "@/lib/adminPartnerPeople";
import { brokeragePeopleEnabled } from "@/lib/adminBrokeragePeople";
import { internalStaffWebEnabled } from "@/lib/adminInternalStaff";
export async function POST(request:NextRequest){
 const configured=process.env.CHARKHOONE_ADMIN_PARTNER_ORIGIN;let origin:URL;
 try{origin=new URL(configured??"");}catch{return new NextResponse(null,{status:503});}
 if(origin.protocol!=="https:"||origin.origin!==configured||request.headers.get("origin")!==origin.origin)return new NextResponse(null,{status:403});
 let form:FormData;try{form=await request.formData();}catch{return new NextResponse(null,{status:400});}
 const target=form.get("target"),kind=form.get("kind"),partner=form.get("partner"),subject=form.get("subject"),search=form.get("search"),page=form.get("accountPage");
 const allowed=new Set(["target","kind","partner","subject","search","accountPage"]);
 if([...form.keys()].some(k=>!allowed.has(k)||form.getAll(k).length!==1)||typeof partner!=="string"||!isUuid(subject)||typeof search!=="string"||search.length>120||typeof page!=="string"||!/^\d{1,5}$/.test(page)||Number(page)<1||Number(page)>10000)return new NextResponse(null,{status:400});
 if(!(target==="internal"&&kind==="internal"&&partner===""&&internalStaffWebEnabled())&&!(target==="brokerage"&&kind==="brokerages"&&isUuid(partner)&&brokeragePeopleEnabled())&&!(target==="people"&&isPeopleKind(kind)&&isUuid(partner)&&peopleWebEnabled()))return new NextResponse(null,{status:404});
 const dest=new URL(target==="internal"?"/admin/users/internal-staff":target==="brokerage"?"/admin/partners/brokerage-people":"/admin/partners/people",origin);
 dest.search=new URLSearchParams({kind:String(kind),partner,subject,search,accountPage:page}).toString();
 try{await pilotApiRequest(`/api/v1/admin/users/${subject}/internal-identity`,{method:"PUT"});dest.searchParams.set("result","saved");}catch{dest.searchParams.set("result","error");}
 return NextResponse.redirect(dest,303);
}
