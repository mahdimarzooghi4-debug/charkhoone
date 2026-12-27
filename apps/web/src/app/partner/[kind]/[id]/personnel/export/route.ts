import {NextResponse} from "next/server";
import {organizationContext} from "../../../organizationContext";
import {readBeneficiaryExport,accountLinkStatusLabel} from "@/lib/organizationBeneficiaryRoster";
import {createCustomerReportXlsx} from "@/lib/customerReportXlsx";
import {isStaffNominationId} from "@/lib/partnerStaffNominations";
export const dynamic="force-dynamic";
export async function GET(_request:Request,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 const headers={"Cache-Control":"private, no-store","X-Content-Type-Options":"nosniff"};
 if(kind!=="organization"||!isStaffNominationId(id))return new NextResponse(null,{status:404,headers});
 const result=await readBeneficiaryExport(await organizationContext(),id);
 if(!result)return new NextResponse(null,{status:404,headers});
 if("tooLarge" in result)return new NextResponse("تعداد افراد بیشتر از ظرفیت یک گزارش است؛ گزارش ناقص ساخته نشد.",{status:409,headers:{...headers,"Content-Type":"text/plain; charset=utf-8"}});
 const date=(v:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(v));
 const body=createCustomerReportXlsx({kind:"personnel",title:"فهرست افراد مشمول سازمان",scope:"افراد معرفی‌شده فعال همین سازمان؛ شناسه‌ها و موبایل پوشیده هستند",headers:["نام","نام خانوادگی","کد ملی پوشیده","موبایل پوشیده","تاریخ ثبت","وضعیت معرفی","ارتباط حساب"],rows:result.items.map(x=>[x.firstName??"ثبت نشده",x.lastName??"ثبت نشده",x.maskedNationalId,x.maskedMobile??"ثبت نشده",date(x.addedAtUtc),x.maskedMobile?"معرفی‌شده":"اطلاعات نیازمند تکمیل",accountLinkStatusLabel(x.accountLinkStatus)])},date(new Date().toISOString()));
 return new NextResponse(body,{status:200,headers:{...headers,"Content-Type":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","Content-Disposition":'attachment; filename="organization-personnel.xlsx"'}});
}
