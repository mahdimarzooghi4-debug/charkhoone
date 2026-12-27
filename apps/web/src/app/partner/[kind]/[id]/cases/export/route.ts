import {NextResponse} from "next/server";
import {organizationContext} from "../../../organizationContext";
import {requestOrganizationCases} from "@/lib/organizationCases";
import {createCustomerReportXlsx} from "@/lib/customerReportXlsx";
import {caseId,organizationCaseStateLabel,organizationContractStatusLabel,shareLabel} from "@/lib/organizationCaseConsentData";
export const dynamic="force-dynamic";
export async function GET(request:Request,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 const headers={"Cache-Control":"private, no-store","X-Content-Type-Options":"nosniff"};
 if(kind!=="organization"||!caseId(id))return new NextResponse(null,{status:404,headers});
 const q=new URL(request.url).searchParams;const raw=q.getAll("memberId");
 if([...q.keys()].some(k=>k!=="memberId")||raw.length>1||raw.length===1&&!caseId(raw[0]))return new NextResponse(null,{status:400,headers});
 const memberId=raw[0];
 const result=await requestOrganizationCases(await organizationContext(),id,1,true,undefined,memberId);
 if(!result)return new NextResponse(null,{status:404,headers});
 const date=(v:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(v));
 const body=createCustomerReportXlsx({kind:"partner",title:memberId?"درخواست‌های فرد انتخاب‌شده":"درخواست‌های سازمانی",scope:"درخواست‌های ثبت‌شده با رضایت؛ سهم‌ها درصد توافق‌شده و نه مبلغ یا سند پرداخت هستند.",headers:["نام","نام خانوادگی","طرح","نسخه","بانک","سهم سازمان","سهم مستأجر","تاریخ ثبت","وضعیت","وضعیت قرارداد مرتبط"],rows:result.items.map(x=>[x.firstName??"ثبت نشده",x.lastName??"ثبت نشده",x.title,x.version,x.bankName,shareLabel(x.organizationShareBps),shareLabel(x.tenantShareBps),date(x.consentedAtUtc),organizationCaseStateLabel(x.caseState),organizationContractStatusLabel(x.contractStatus)])},date(new Date().toISOString()));
 return new NextResponse(body,{status:200,headers:{...headers,"Content-Type":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","Content-Disposition":'attachment; filename="organization-cases.xlsx"'}});
}
