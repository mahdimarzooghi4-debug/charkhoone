"use server";
import { parseCreatedDraft } from "@/lib/customerPanelData";
import { customerApi, readCustomerDashboard } from "@/lib/customerPanelApi";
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
