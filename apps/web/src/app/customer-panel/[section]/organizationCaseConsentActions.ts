"use server";
import {customerApi,readCustomerCaseConsent} from "@/lib/customerPanelApi";
import {caseId,parseCanonicalOrganizationSelectionForm} from "@/lib/organizationCaseConsentData";
import {revalidatePath} from "next/cache";
type Result={ok:boolean;message:string};
const refresh=()=>{revalidatePath("/user/contracts/register/plans");revalidatePath("/customer-panel/plans");revalidatePath("/user/contracts/register");};
export async function captureOrganizationCase(_previous:Result,form:FormData):Promise<Result>{
 const app=form.get("applicationId"),acceptanceId=form.get("acceptanceId"),organizationId=form.get("organizationId"),planVersionId=form.get("planVersionId"),share=form.get("organizationShareBps");
 if(!caseId(app)||!caseId(acceptanceId)||!caseId(organizationId)||!caseId(planVersionId)||typeof share!=="string"||!/^\d{1,5}$/.test(share)||Number(share)>10000||form.get("confirm")!=="yes")return {ok:false,message:"طرح، سهم پرداخت و رضایت نمایش پرونده را تأیید کنید."};
 const response=await customerApi(`/api/v1/credit-applications/${app}/organization-plan-consent`,"POST",{acceptanceId,organizationId,planVersionId,organizationShareBps:Number(share),confirm:true});
 refresh();return response?.status===204?{ok:true,message:"درخواست سازمانی ثبت شد؛ تأیید وام یا پرداخت انجام نشده است."}:{ok:false,message:"ثبت درخواست تأیید نشد. وضعیت طرح و معرفی خود را دوباره بررسی کنید."};
}
export async function withdrawOrganizationCase(_previous:Result,form:FormData):Promise<Result>{
 const app=form.get("applicationId"),selection=form.get("selectionId");
 if(!caseId(app)||!caseId(selection)||form.get("confirm")!=="yes")return {ok:false,message:"لغو درخواست سازمانی را تأیید کنید."};
 const response=await customerApi(`/api/v1/credit-applications/${app}/organization-plan-consent/${selection}/withdraw`,"POST",{confirm:true});
 refresh();return response?.status===204?{ok:true,message:"درخواست سازمانی لغو شد."}:{ok:false,message:"لغو درخواست تأیید نشد."};
}

export async function bindCanonicalOrganizationCase(_previous:Result,form:FormData):Promise<Result>{
 // Independent server-side flag; no client-supplied mode or public-plan fallback.
 if(process.env.CHARKHOONE_ORGANIZATION_CANONICAL_SELECTION_WEB_ENABLED!=="true")return {ok:false,message:"انتخاب نهایی این طرح هنوز در دسترس نیست."};
 const input=parseCanonicalOrganizationSelectionForm(form);
 if(!input)return {ok:false,message:"انتخاب نهایی همین درخواست را تأیید کنید."};
 const {applicationId,selectionId}=input;
 const response=await customerApi(`/api/v1/credit-applications/${applicationId}/organization-plan-consent/${selectionId}/bind`,"POST",{confirm:true});
 refresh();
 if(response?.status!==204)return {ok:false,message:"انتخاب نهایی تأیید نشد. اعتبار طرح، معرفی و رضایت خود را دوباره بررسی کنید."};
 const current=(await readCustomerCaseConsent(applicationId))?.current;
 return current?.id===selectionId.toLowerCase()&&(current.caseState==="PlanBound"||current.caseState==="ContractLinked")
   ?{ok:true,message:"انتخاب طرح برای همین پرونده ثبت شد؛ تأیید وام و پرداخت هنوز انجام نشده است."}
   :{ok:false,message:"نتیجه انتخاب نهایی هنوز قابل تأیید نیست. وضعیت همین درخواست را دوباره بررسی کنید."};
}
