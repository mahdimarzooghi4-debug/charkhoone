import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import SettingsTabs from "./SettingsTabs";

const previewMetrics = [
  { label: "محیط عملیاتی", value: "Production", note: "محیط نمونه در طرح مرجع" },
  { label: "وضعیت پلتفرم", value: "آنلاین", note: "وضعیت نمونه در طرح مرجع" },
  { label: "حالت نگهداری", value: "غیرفعال", note: "آخرین نگهداری نمونه: ۱۴۰۵/۰۵/۲۱" },
  { label: "نیازمند اقدام", value: "۲ مورد", note: "نمونه هشدار سرویس و کلید دسترسی" },
] as const;
const services = [
  { name: "ورود و ثبت‌نام", time: "امروز ۱۴:۳۲", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "احراز هویت", time: "امروز ۱۴:۲۸", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "پرونده‌ها", time: "امروز ۱۴:۳۰", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "پرداخت‌ها", time: "امروز ۱۴:۳۱", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "پیام‌ها و اعلان‌ها", time: "امروز ۱۴:۲۰", status: "محدود", tone: "warning", action: "فعال کردن" },
] as const;

export default async function AdminSettingsPage() {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const previewMode = isAdminPreviewMode();
  const unavailable = "—";
  return (
    <section className="admin-settings admin-settings--general" data-node-id="721:12" data-name="Admin / Settings">
      <header className="admin-settings__header"><h1>تنظیمات عمومی</h1><p>اطلاعات پایه پلتفرم، سلامت سرویس‌ها، دسترسی سراسری و حالت نگهداری چارخونه</p></header>
      <SettingsTabs activePath="/admin/settings" />
      <p className="admin-settings__availability" role="note">{previewMode ? "پیش‌نمایش طراحی؛ همه وضعیت‌ها و اطلاعات زیر نمونه‌اند و هیچ تغییری ثبت نمی‌شود." : "منبع تنظیمات و سلامت سرویس‌ها هنوز به این صفحه متصل نیست. اطلاعات تأییدنشده نمایش داده نمی‌شود و کنترل‌های تغییر تنظیمات غیرفعال‌اند."}</p>
      <section className="admin-settings__metrics" aria-label="وضعیت عمومی">
        {previewMetrics.map(item => <article key={item.label}><span>{item.label}</span><strong>{previewMode ? item.value : unavailable}</strong><small>{previewMode ? item.note : "داده تأییدشده در دسترس نیست"}</small></article>)}
      </section>
      <section className="admin-settings__panel">
        <div className="admin-settings__panel-heading"><h2>اطلاعات پلتفرم و پشتیبانی</h2><p>اطلاعات پایه برای کانال‌های عمومی، پشتیبانی و پیام‌های سیستمی</p></div>
        <div className="admin-settings__fields admin-settings__fields--four">
          <label><span>نام پلتفرم</span><input disabled defaultValue="چارخونه" /></label>
          <label><span>ایمیل پشتیبانی</span><input disabled dir="ltr" defaultValue={previewMode ? "support@charkhooneh.ir" : ""} placeholder="در دسترس نیست" /></label>
          <label><span>شماره پشتیبانی</span><input disabled defaultValue={previewMode ? "۰۲۱-۹۱۰۰۰۰۰۰" : ""} placeholder="در دسترس نیست" /></label>
          <label><span>منطقه زمانی</span><input disabled defaultValue={previewMode ? "تهران (UTC+03:30)" : ""} placeholder="در دسترس نیست" /></label>
        </div>
        <button className="admin-settings__primary" type="button" disabled>ذخیره اطلاعات</button>
      </section>
      <section className="admin-settings__panel">
        <div className="admin-settings__panel-heading"><h2>کنترل سرویس‌های اصلی</h2><p>مشاهده وضعیت سرویس‌ها و کنترل دسترسی پس از اتصال منبع معتبر</p></div>
        <div className="admin-settings__service-table" role="table" aria-label="سرویس‌های اصلی">
          <div className="admin-settings__service-row admin-settings__service-row--head" role="row"><span role="columnheader">اقدام</span><span role="columnheader">وضعیت</span><span role="columnheader">آخرین بررسی</span><span role="columnheader">سرویس</span></div>
          {services.map(item => <div className="admin-settings__service-row" role="row" key={item.name}>
            <span role="cell"><button type="button" disabled className="admin-settings__secondary admin-settings__secondary--small">{previewMode ? item.action : "تغییر وضعیت"}</button></span>
            <span role="cell"><b className={`admin-settings__badge admin-settings__badge--${previewMode ? item.tone : "neutral"}`}>{previewMode ? item.status : "نامشخص"}</b></span>
            <span role="cell">{previewMode ? item.time : unavailable}</span><strong role="cell">{item.name}</strong>
          </div>)}
        </div>
      </section>
      <div className="admin-settings__split">
        <section className="admin-settings__panel">
          <div className="admin-settings__panel-heading"><h2>حالت نگهداری و پیام سراسری</h2><p>وضعیت نگهداری برنامه‌ریزی‌شده و پیام عمومی کاربران</p></div>
          <div className="admin-settings__mini-grid"><article><span>وضعیت فعلی</span><strong>{previewMode ? "غیرفعال" : unavailable}</strong></article><article><span>بازه برنامه‌ریزی‌شده</span><strong>{previewMode ? "تعریف نشده" : unavailable}</strong></article><article><span>پیام کاربران</span><strong>{previewMode ? "سامانه در دسترس است" : unavailable}</strong></article></div>
        </section>
        <section className="admin-settings__panel">
          <div className="admin-settings__panel-heading"><h2>کنترل دسترسی سراسری</h2><p>وضعیت امکان ثبت‌نام، ایجاد پرونده و پرداخت جدید</p></div>
          <div className="admin-settings__mini-grid">{["ثبت‌نام جدید", "ایجاد پرونده", "پرداخت جدید"].map(label => <article key={label}><span>{label}</span><strong className={previewMode ? "admin-settings__ok" : undefined}>{previewMode ? "مجاز" : unavailable}</strong></article>)}</div>
          <button className="admin-settings__primary" type="button" disabled>ذخیره دسترسی‌ها</button>
        </section>
      </div>
      <p className="admin-settings__audit">{previewMode ? "آخرین تغییر نمونه: امروز ۱۳:۵۵" : "سابقه تغییر تنظیمات عمومی هنوز به این صفحه متصل نیست."}</p>
    </section>
  );
}
