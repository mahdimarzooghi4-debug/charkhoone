"use server";
import {customerApi} from "@/lib/customerPanelApi";
import {consentId,normalizeOrganizationCode,parseLinkPreview,type LinkPreview} from "@/lib/customerOrganizationLinks";
import {revalidatePath} from "next/cache";
type PreviewState={message:string;preview:LinkPreview|null};
type ActionState={message:string;ok:boolean};
const refresh=()=>{revalidatePath("/user/account");revalidatePath("/customer-panel/account");};
export async function previewOrganizationLink(_previous:PreviewState,form:FormData):Promise<PreviewState>{
 const code=normalizeOrganizationCode(form.get("organizationCode"));
 if(!code)return {message:"کد همکاری سازمان را وارد کنید.",preview:null};
 const response=await customerApi("/api/v1/mobile/account/organization-links/preview","POST",{organizationCode:code});
 const preview=response?.ok?parseLinkPreview(await response.json().catch(()=>null),code):null;
 return preview?{preview,message:""}:{preview:null,message:"ارتباط تأیید نشد. کد همکاری، اطلاعات معرفی و تأیید هویت خود را بررسی کنید."};
}
export async function consentOrganizationLink(_previous:ActionState,form:FormData):Promise<ActionState>{
 const code=normalizeOrganizationCode(form.get("organizationCode")),id=form.get("organizationId");
 if(!code||!consentId(id)||form.get("confirm")!=="yes")return {ok:false,message:"رضایت را صریحاً تأیید کنید."};
 const response=await customerApi("/api/v1/mobile/account/organization-links/consent","POST",{organizationCode:code,organizationId:id,confirm:true});
 if(response?.status!==204)return {ok:false,message:"ارتباط ثبت نشد. دوباره وضعیت اطلاعات و تأیید هویت را بررسی کنید."};
 refresh();return {ok:true,message:"ارتباط حساب با سازمان ثبت شد."};
}
export async function revokeOrganizationLink(_previous:ActionState,form:FormData):Promise<ActionState>{
 const id=form.get("consentId");
 if(!consentId(id)||form.get("confirm")!=="yes")return {ok:false,message:"لغو ارتباط را تأیید کنید."};
 const response=await customerApi(`/api/v1/mobile/account/organization-links/${id}/revoke`,"POST");
 if(response?.status!==204)return {ok:false,message:"لغو ارتباط انجام نشد."};
 refresh();return {ok:true,message:"رضایت نمایش ارتباط لغو شد."};
}
