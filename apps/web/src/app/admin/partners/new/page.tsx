import Link from "next/link";
import { redirect } from "next/navigation";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";

export default async function AdminAddPartnerPage() {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  if (!isAdminPreviewMode()) redirect("/admin/partners#register-partner");
  return (
    <section
      className="admin-partner-form"
      data-node-id="725:14"
      data-name="Admin / Partners / Add Partner"
    >
      <header className="admin-partner-form__header">
        <Link className="admin-partner-form__back" href="/admin/partners">
          بازگشت به همکاران
        </Link>
        <div className="admin-partner-form__heading">
          <h1>افزودن همکار</h1>
          <p>اطلاعات همکاری، اتصال و شرایط مالی همکار جدید را ثبت کنید.</p>
        </div>
      </header>

      <section className="admin-partner-form__card" aria-label="افزودن همکار جدید">
        <h2>اطلاعات پایه و اتصال</h2>
        <div className="admin-partner-form__divider" aria-hidden="true" />

        <div className="admin-partner-form__grid">
          <label className="admin-partner-form__field">
            <span>نام همکار</span>
            <input disabled type="text" placeholder="نام رسمی همکار" />
          </label>

          <label className="admin-partner-form__field">
            <span>شناسه همکار</span>
            <input disabled type="text" defaultValue="PRT-۱۴۰۵-۰۲۵" readOnly />
          </label>

          <label className="admin-partner-form__field">
            <span>نوع اتصال</span>
            <select disabled defaultValue="">
              <option value="" disabled>API / Webhook / دستی</option>
              <option value="api">API</option>
              <option value="webhook">Webhook</option>
              <option value="manual">دستی</option>
            </select>
          </label>

          <label className="admin-partner-form__field">
            <span>نوع همکار</span>
            <select disabled defaultValue="">
              <option value="" disabled>بانک / صندوق / کارگزاری / سازمان</option>
              <option value="bank">بانک</option>
              <option value="fund">صندوق</option>
              <option value="brokerage">کارگزاری</option>
              <option value="organization">سازمان</option>
            </select>
          </label>

          <label className="admin-partner-form__field">
            <span>دوره تسویه</span>
            <select disabled defaultValue="">
              <option value="" disabled>روزانه / هفتگی / ماهانه</option>
              <option value="daily">روزانه</option>
              <option value="weekly">هفتگی</option>
              <option value="monthly">ماهانه</option>
            </select>
          </label>

          <label className="admin-partner-form__field">
            <span>مدل مالی همکاری</span>
            <select disabled defaultValue="">
              <option value="" disabled>درصدی / ثابت / ترکیبی</option>
              <option value="percentage">درصدی</option>
              <option value="fixed">ثابت</option>
              <option value="hybrid">ترکیبی</option>
            </select>
          </label>

          <label className="admin-partner-form__field">
            <span>سهم چارخونه</span>
            <input disabled type="text" inputMode="decimal" placeholder="مثلاً ۱.۵٪" />
          </label>

          <label className="admin-partner-form__field">
            <span>شماره شبا تسویه</span>
            <input disabled type="text" dir="ltr" placeholder="IR-- ---- ---- ---- ---- ---- --" />
          </label>

          <label className="admin-partner-form__field">
            <span>پایان قرارداد</span>
            <input disabled type="text" inputMode="numeric" defaultValue="۱۴۰۶/۰۱/۰۱" />
          </label>

          <label className="admin-partner-form__field">
            <span>شروع قرارداد</span>
            <input disabled type="text" inputMode="numeric" defaultValue="۱۴۰۵/۰۱/۰۱" />
          </label>
        </div>

        <div className="admin-partner-form__actions">
          <Link className="admin-partner-form__cancel" href="/admin/partners">
            انصراف
          </Link>
          <button className="admin-partner-form__submit" type="button" disabled>
            ثبت همکار
          </button>
        </div>
      </section>
    </section>
  );
}
