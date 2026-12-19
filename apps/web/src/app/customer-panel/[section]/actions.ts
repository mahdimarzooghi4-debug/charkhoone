"use server";
import { customerApi } from "@/lib/customerPanelApi";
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
