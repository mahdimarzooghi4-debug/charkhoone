import SettingsTabs from "./SettingsTabs";
import Link from "next/link";

const title = {
  "/admin/settings/calculator": "ماشین‌حساب",
  "/admin/settings/website": "سایت",
  "/admin/settings/sms": "پیامک",
  "/admin/settings/integrations": "اتصال سرویس‌ها (API)",
  "/admin/settings/financial-products": "طرح‌های مالی",
  "/admin/settings/membership-plans": "طرح‌های عضویت",
} as const;
export type SpecialtyPath = keyof typeof title;

const sections: Record<SpecialtyPath, readonly string[]> = {
  "/admin/settings/calculator": ["قواعد و نسخه‌بندی", "ذخیره پیش‌نویس و انتشار"],
  "/admin/settings/website": ["بخش‌های صفحه اصلی", "دانلود اپ و لینک‌ها", "پاورقی و صفحات حقوقی", "انتشار سایت"],
  "/admin/settings/sms": ["اتصال سامانه پیامکی", "قالب‌ها و ارسال آزمایشی"],
  "/admin/settings/integrations": ["اتصال‌های سرویس", "کلیدهای دسترسی و وب‌هوک", "آزمون ارائه‌دهنده"],
  "/admin/settings/financial-products": ["ویرایش و انتشار طرح مالی"],
  "/admin/settings/membership-plans": ["فهرست طرح‌ها", "ثبت، ویرایش و انتشار طرح عضویت"],
};

export default function UnavailableSettings({ path, detail = false }: { path: SpecialtyPath; detail?: boolean }) {
  return <section className="admin-settings" dir="rtl">
    <header className="admin-settings__header"><h1>تنظیمات {title[path]}</h1></header>
    <SettingsTabs activePath={path}/>
    <p className="admin-settings__availability" role="note">منبع عملیاتی این کنترل‌ها هنوز متصل نیست. اطلاعات نمونه یا نتیجه ساختگی نمایش داده نمی‌شود.</p>
    {sections[path].map(label => <section className="admin-settings__panel" key={label}>
      <div className="admin-settings__panel-heading"><h2>{label}</h2><p>تا زمان اتصال سرویس معتبر، تغییر یا انتشار امکان‌پذیر نیست.</p></div>
      <button className="admin-settings__secondary" type="button" disabled>در دسترس نیست</button>
    </section>)}
    {detail ? <Link className="admin-settings__secondary" href={path}>بازگشت به {title[path]}</Link> : null}
  </section>;
}
