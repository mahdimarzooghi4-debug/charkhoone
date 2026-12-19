"use server";
import { parseCreatedDraft, parsePlanChoice, matchesPlanSelection } from "@/lib/customerPanelData";
import { customerApi, readCustomerDashboard, readCustomerLoanPlans } from "@/lib/customerPanelApi";
import { revalidatePath } from "next/cache";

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

export async function createCustomerDraft(_previous: { message: string; ok: boolean }, form: FormData) {
  if (form.get("confirmDraft") !== "yes") return { ok: false, message: "درخواست ایجاد پیش‌نویس را تأیید کنید." };
  const { registration } = await readCustomerDashboard();
  if (!registration) return { ok: false, message: "وضعیت درخواست فعلی در دسترس نیست؛ پیش‌نویس ایجاد نشد." };
  if (registration.application) return { ok: false, message: "یک درخواست قبلاً ثبت شده است. وضعیت آن را در همین صفحه بررسی کنید." };
  // No PDF data, national ID, browser-selected user ID, submission or credit inquiry.
  const response = await customerApi("/api/v1/credit-applications", "POST");
  if (response?.status !== 201 || !parseCreatedDraft(await response.json().catch(() => null))) {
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
    return { ok: false, message: "مرحله یا شناسه درخواست تغییر کرده است. صفحه را دوباره بارگذاری کنید." };
  const { plans } = await readCustomerLoanPlans(application.creditApplicationId);
  if (!plans?.some(p => p.planId === choice.planId && p.version === choice.version))
    return { ok: false, message: "این نسخه طرح اکنون قابل انتخاب نیست." };
  const response = await customerApi(`/api/v1/credit-applications/${application.creditApplicationId}/loan-plan`, "POST", choice);
  const payload: unknown = await response?.json().catch(() => null);
  revalidatePath("/user/contracts/register/plans");
  revalidatePath("/customer-panel/plans");
  revalidatePath("/user/contracts/register");
  revalidatePath("/customer-panel/register");
  if (!response?.ok || !matchesPlanSelection(payload, application.creditApplicationId, choice))
    return { ok: false, message: "انتخاب طرح تأیید نشد. وضعیت درخواست را قبل از تلاش دوباره بررسی کنید." };
  return { ok: true, message: "نسخه طرح در درخواست ثبت شد؛ تأیید وام و ثبت قرارداد هنوز انجام نشده است." };
}
