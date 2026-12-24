import { redirect } from "next/navigation";
import { readCreditVerificationStatus } from "@/lib/customerPanelApi";
import type { RegistrationApplication } from "@/lib/customerPanelData";
import styles from "@/app/user/contracts/page.module.css";
import formStyles from "@/app/user/contracts/register/page.module.css";
import ui from "./LivePanel.module.css";

export async function LiveCreditVerification({ application }: { application: RegistrationApplication | null }) {
  const result = application ? await readCreditVerificationStatus(application.creditApplicationId) : null;
  if (result?.unauthorized) redirect("/login");
  return <>
    <a className={ui.secondary} href="/user/contracts/register">بازگشت به درخواست</a>
    <section className={styles.contractCard}>
      <h2>تأیید کد شرکت اعتبارسنجی</h2>
      <p>پس از اتصال شرکت اعتبارسنجی، ابتدا درخواست و هزینه استعلام را تأیید می‌کنید. سپس شرکت کد را برای موبایل شما می‌فرستد؛ این کد مستقل از کد ورود چارخونه است.</p>
      <p className={ui.notice} role="status">{!application ? "درخواست تأمین مالی ثبت نشده است." :
        result?.state ? "سرویس ارسال کد شرکت اعتبارسنجی هنوز متصل نیست." : "وضعیت سرویس در دسترس نیست."}</p>
      <div className={ui.uploadForm}>
        <button type="button" className={ui.primary} disabled>ارسال کد اعتبارسنجی (غیرفعال)</button>
        <label htmlFor="credit-provider-otp">کد پیامک شرکت اعتبارسنجی</label>
        <input id="credit-provider-otp" className={formStyles.trackingInput} disabled value="" readOnly />
        <button type="button" className={ui.primary} disabled>تأیید کد (غیرفعال)</button>
      </div>
      <p>فعلاً هیچ کد، استعلام یا هزینه‌ای از این صفحه ثبت نمی‌شود.</p>
    </section>
  </>;
}
