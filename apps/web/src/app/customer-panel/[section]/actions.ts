"use server";
import { confirmationId, confirmationRevision, confirmedResult } from "@/lib/finalConfirmationData";
import { parseCreatedDraft, parsePlanChoice, matchesPlanSelection } from "@/lib/customerPanelData";
import { membershipId, canUseMembership, canUseBoundMembership, parseMembershipUsage } from "@/lib/membershipData";
import { customerApi, readCustomerDashboard, readCustomerLoanPlans, readMembershipPurchases, readFinalConfirmation } from "@/lib/customerPanelApi";
import { readBoundMembershipReadiness } from "@/lib/boundContributionApi";
import { completeSummary, parseIntake, sameSummary, intakeId } from "@/lib/customerIntakeData";
import { revalidatePath } from "next/cache";
import { normalizeCustomerNationalId,parseCustomerNationalId } from "@/lib/customerNationalIdData";

export async function saveAccountName(_previous: { message: string; ok: boolean }, form: FormData) {
  const field = form.get("preferredName");
  const name = typeof field === "string" ? field.trim() : "";
  if (name.length < 2 || name.length > 120 || /[\u0000-\u001f\u007f]/.test(name))
    return { ok: false, message: "نام باید بین ۲ تا ۱۲۰ نویسه باشد." };
  const response = await customerApi("/api/v1/mobile/account/name", "PUT", { preferredName: name });
  if (!response?.ok) return { ok: false, message: "ذخیره نام انجام نشد. دوباره تلاش کنید." };
  revalidatePath("/user/account");
  revalidatePath("/customer-panel/account");
  return { ok: true, message: "نام شما ذخیره شد." };
}

export async function saveAccountNationalId(_previous:{message:string;ok:boolean},form:FormData){
  const nationalId=normalizeCustomerNationalId(form.get("nationalId"));
  if(!nationalId)return {ok:false,message:"کد ملی باید ده رقم معتبر باشد."};
  const response=await customerApi("/api/v1/mobile/account/national-id","PUT",{nationalId});
  const result=response?.ok?parseCustomerNationalId(await response.json().catch(()=>null)):null;
  if(!result?.saved)return {ok:false,message:"ذخیره کد ملی انجام نشد. دوباره تلاش کنید."};
  revalidatePath("/user/account");revalidatePath("/customer-panel/account");
  return {ok:true,message:"کد ملی ذخیره شد."};
}
export async function saveAccountPhoto(_previous:{message:string;ok:boolean},form:FormData){
  const operation=form.get("operation");
  let response:Response|null=null;
  let expectedAvatar:string|null=null;
  if(operation==="remove")response=await customerApi("/api/v1/mobile/account/photo","DELETE");
  else if(operation==="upload"){
    const file=form.get("photo");
    if(!(file instanceof File)||file.size<16||file.size>500000||!["image/jpeg","image/png","image/webp"].includes(file.type))
      return {ok:false,message:"یک تصویر JPEG، PNG یا WebP با حجم حداکثر ۵۰۰ کیلوبایت انتخاب کنید."};
    const dataUrl=`data:${file.type};base64,${Buffer.from(await file.arrayBuffer()).toString("base64")}`;
    expectedAvatar=dataUrl;
    response=await customerApi("/api/v1/mobile/account/photo","PUT",{dataUrl});
  }
  const persisted=response?.ok?await response.json().catch(()=>null):null;
  if(!persisted||persisted.avatarDataUrl!==expectedAvatar)return {ok:false,message:"تغییر تصویر انجام نشد. دوباره تلاش کنید."};
  revalidatePath("/user/account");revalidatePath("/customer-panel/account");
  return {ok:true,message:operation==="remove"?"تصویر پروفایل حذف شد.":"تصویر پروفایل ذخیره شد."};
}

export async function createCustomerDraft(_previous: { message: string; ok: boolean }, form: FormData) {
  if (form.get("confirmDraft") !== "yes") return { ok: false, message: "درخواست ایجاد پیش‌نویس را تأیید کنید." };
  const { registration } = await readCustomerDashboard();
  if (!registration) return { ok: false, message: "وضعیت درخواست فعلی در دسترس نیست؛ پیش‌نویس ایجاد نشد." };
  if (registration.application) return { ok: false, message: "یک درخواست قبلاً ثبت شده است. وضعیت آن را در همین صفحه بررسی کنید." };
  // No PDF data, national ID, browser-selected user ID, submission or credit inquiry.
  const response = await customerApi("/api/v1/customer/contract-registration/draft", "POST", { role: "Tenant", confirm: true });
  if ((response?.status !== 201 && response?.status !== 200) || !parseCreatedDraft(await response.json().catch(() => null))) {
    revalidatePath("/user/contracts/register");
    return { ok: false, message: "ایجاد پیش‌نویس تأیید نشد. قبل از تلاش دوباره وضعیت درخواست را بررسی کنید." };
  }
  revalidatePath("/user/contracts/register");
  revalidatePath("/customer-panel/register");
  return { ok: true, message: "پیش‌نویس درخواست تأمین مالی ایجاد شد؛ قرارداد ثبت نشده و درخواست نهایی ارسال نشده است." };
}

export async function selectCustomerLoanPlan(_previous: { message: string; ok: boolean }, form: FormData) {
  const choice = parsePlanChoice(form.get("plan"));
  if (!choice || form.get("confirmPlan") !== "yes")
    return { ok: false, message: "طرح و تأیید انتخاب آن الزامی است." };
  const { registration } = await readCustomerDashboard();
  const application = registration?.application;
  if (!application || application.status !== "PlanSelectionPending" ||
      form.get("applicationId") !== application.creditApplicationId)
    return { ok: false, message: "وضعیت درخواست تغییر کرده است. لطفاً صفحه را تازه‌سازی کنید." };
  const { plans } = await readCustomerLoanPlans(application.creditApplicationId);
  const selected = plans?.find(p => p.planId === choice.planId && p.version === choice.version);
  if (!selected)
    return { ok: false, message: "این نسخه طرح اکنون قابل انتخاب نیست." };
  const response = await customerApi(`/api/v1/credit-applications/${application.creditApplicationId}/loan-plan`, "POST", selected.structuredPublicTerms ? { ...choice, confirmStructuredPlan: true } : choice);
  const payload: unknown = await response?.json().catch(() => null);
  revalidatePath("/user/contracts/register/plans");
  revalidatePath("/customer-panel/plans");
  revalidatePath("/user/contracts/register");
  revalidatePath("/customer-panel/register");
  if (!response?.ok || !matchesPlanSelection(payload, application.creditApplicationId, choice))
    return { ok: false, message: "انتخاب طرح تأیید نشد. وضعیت درخواست را قبل از تلاش دوباره بررسی کنید." };
  return { ok: true, message: "طرح انتخابی ثبت شد؛ تأیید وام و ثبت قرارداد هنوز انجام نشده است." };
}

export async function useCustomerMembership(_previous: { message: string; ok: boolean }, form: FormData) {
  const purchaseId = form.get("purchaseId"), applicationId = form.get("applicationId"), rawPage = form.get("purchasePage");
  if (form.get("confirmUse") !== "yes" || !membershipId(purchaseId) || !membershipId(applicationId) ||
      typeof rawPage !== "string" || !/^[1-9]\d{0,4}$/.test(rawPage) || Number(rawPage) > 10000)
    return { ok: false, message: "درخواست استفاده معتبر نیست." };
  const page = Number(rawPage);
  const [dashboard, purchases] = await Promise.all([readCustomerDashboard(), readMembershipPurchases(page)]);
  const bound=dashboard.dashboard&&dashboard.registration?.application?.status==="FundingPending"&&dashboard.registration.application.creditApplicationId===applicationId?await readBoundMembershipReadiness(applicationId):null;
  const funding = bound??dashboard.approvedFunding;
  const item = purchases.data?.items.find(p => p.id === purchaseId);
  if (!funding || funding.applicationId !== applicationId || !item || !purchases.data ||
      !(bound?canUseBoundMembership(item,purchases.data.usageEnabled,funding.approvedLoanRial):canUseMembership(item, purchases.data.usageEnabled, dashboard.registration?.application?.status, funding.approvedLoanRial)))
    return { ok: false, message: "شرایط پرونده یا اعتبار عضویت تغییر کرده است. اطلاعات را دوباره بررسی کنید." };
  const response = await customerApi(`/api/v1/mobile/membership/purchases/${purchaseId}/use`, "POST", { applicationId });
  const result = response?.ok ? parseMembershipUsage(await response.json().catch(() => null)) : null;
  revalidatePath("/user/contracts/register/plans/membership");
  revalidatePath("/customer-panel/membership");
  if (!result) return { ok: false, message: "ثبت استفاده تأیید نشد. وضعیت پرونده و عضویت را قبل از تلاش دوباره بررسی کنید." };
  return { ok: true, message: result.outcome === "Existing" ? "این عضویت قبلاً برای همین پرونده ثبت شده است." : "استفاده عضویت برای پرونده ثبت شد." };
}

export async function recordFinalConfirmation(_previous: {message:string;ok:boolean}, form: FormData) {
  const id = form.get("contractId"), revision = form.get("revision");
  if (form.get("confirm") !== "yes" || !confirmationId(id) || !confirmationRevision(revision))
    return {ok:false,message:"تأیید آگاهانه شرایط فعلی قرارداد لازم است."};
  const {state} = await readFinalConfirmation(id);
  if (!state || !state.canConfirm || state.revision !== revision)
    return {ok:false,message:"شرایط قرارداد تغییر کرده یا هنوز آماده تأیید نیست."};
  const response = await customerApi(`/api/v1/customer/contracts/${id}/final-confirmation`,"POST",{confirm:true,revision});
  const result = await response?.json().catch(()=>null);
  revalidatePath("/user/contracts"); revalidatePath("/customer-panel/contracts");
  if (!response?.ok || !confirmedResult(result,id)) return {ok:false,message:"ثبت تأیید مشخص نیست؛ وضعیت را دوباره بررسی کنید."};
  return {ok:true,message:"تأیید شما ثبت شد. فعال‌سازی پس از بررسی نهایی سامانه انجام می‌شود."};
}

export async function saveConfirmedCustomerIntake(_previous:{message:string;ok:boolean},form:FormData){
 const raw=form.get("summary"),intent=form.get("intent");
 if(form.get("confirmSummary")!=="yes"||typeof raw!=="string"||raw.length>16000||!["draft","next"].includes(String(intent)))return {ok:false,message:"تأیید خلاصه قرارداد ضروری است."};
 let fields:unknown;try{fields=JSON.parse(raw);}catch{return {ok:false,message:"خلاصه معتبر نیست."};}
 if(!fields||typeof fields!=="object"||Array.isArray(fields)||!completeSummary(fields as Parameters<typeof completeSummary>[0]))return {ok:false,message:"اطلاعات ضروری قرارداد کامل نیست."};
 const summary=fields as NonNullable<Parameters<typeof completeSummary>[0]>;
 const saved=await customerApi("/api/v1/customer/contract-intake","POST",{role:"Tenant",confirm:true,fields:summary});
 let intake;try{intake=saved?.ok?parseIntake(await saved.json()):null;}catch{intake=null;}
 revalidatePath("/user/contracts/register");revalidatePath("/customer-panel/register");
 if(!intake||!sameSummary(summary,intake.summary))return {ok:false,message:"ذخیره خلاصه تأیید نشد."};
 if(intent==="draft")return {ok:true,message:"پیش‌نویس شما ذخیره شد؛ هنوز به بانک ارسال نشده است."};
 const advance=await customerApi(`/api/v1/customer/contract-intake/${intake.applicationId}/next`,"POST",{revision:intake.revision,confirmIdentity:form.get("confirmIdentity")==="yes"});
 const result=await advance?.json().catch(()=>null);
 revalidatePath("/user/contracts/register");revalidatePath("/customer-panel/register");
 if(!advance?.ok||result?.applicationId!==intake.applicationId||result.status!=="IdentityPending")return {ok:false,message:result?.code==="national_id_required"?"ابتدا کد ملی را در حساب من ثبت کنید.":result?.code==="identity_consent_required"?"رضایت تطبیق هویت را تأیید کنید.":result?.code==="identity_mismatch"?"شماره موبایل و کد ملی تطبیق ندارند.":"ادامه پرونده هنوز ممکن نیست؛ پیش‌نویس شما محفوظ است."};
 return {ok:true,message:"درخواست وارد مسیر بررسی هویت شد. وضعیت پرونده را پیگیری کنید."};
}
export async function confirmCustomerBankSummary(_previous:{message:string;ok:boolean},form:FormData){
 const id=form.get("applicationId"),revision=form.get("revision");
 if(!intakeId(id)||typeof revision!=="string"||! /^[a-f0-9]{64}$/.test(revision)||form.get("confirmBank")!=="yes")return {ok:false,message:"تأیید جمع‌بندی ضروری است."};
 const r=await customerApi(`/api/v1/customer/contract-intake/${id}/bank-confirm`,"POST",{revision,confirm:true});
 const result=await r?.json().catch(()=>null);
 revalidatePath("/user/contracts/register");revalidatePath("/customer-panel/register");
 return r?.ok&&result?.applicationId===id&&typeof result.status==="string"?{ok:true,message:"پاسخ ثبت شد؛ وضعیت درخواست را پیگیری کنید."}:{ok:false,message:"ارسال تأیید نشد. وضعیت درخواست را دوباره بررسی کنید."};
}

export async function prepareCustomerMembership(_previous:{message:string;ok:boolean},form:FormData){
 const applicationId=form.get("applicationId"),planId=form.get("planId"),revision=Number(form.get("revision"));
 if(!intakeId(applicationId)||!intakeId(planId)||!Number.isSafeInteger(revision)||revision<1||form.get("confirm")!=="yes")return {ok:false,message:"انتخاب طرح را تأیید کنید."};
 const dashboard=await readCustomerDashboard();
 const app=dashboard.registration?.application;
 if(!dashboard.dashboard||app?.creditApplicationId!==applicationId)return {ok:false,message:"وضعیت پرونده تغییر کرده است."};
 if(app.status==="FundingPending"){
   if(!await readBoundMembershipReadiness(applicationId))return {ok:false,message:"شرایط پرونده برای انتخاب عضویت تأیید نشد."};
 }else if(dashboard.approvedFunding?.applicationId!==applicationId)return {ok:false,message:"شرایط پرونده برای انتخاب عضویت تأیید نشد."};
 const r=await customerApi("/api/v1/mobile/membership/purchases/prepare","POST",{applicationId,planId,revision,confirm:true});
 const result=await r?.json().catch(()=>null);
 revalidatePath("/user/contracts/register/plans/membership");revalidatePath("/customer-panel/membership");
 return r?.ok&&intakeId(result?.purchaseId)&&result.planId===planId&&result.revision===revision&&result.paymentAvailable===false?{ok:true,message:"طرح انتخاب شد؛ عضویت پس از تأیید پرداخت فعال می‌شود."}:{ok:false,message:"انتخاب طرح تأیید نشد."};
}
