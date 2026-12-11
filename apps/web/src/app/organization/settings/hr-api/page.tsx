import Link from "next/link";

export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl">
    <header className="org-settings__header"><h1>اتصال منابع انسانی</h1></header>
    <article className="org-settings-card">
      <h2>هنوز فعال نیست</h2>
      <p role="status">سرویس سازمانی برای معرفی افراد یا استعلام موردی واجد شرایط بودن هنوز وصل نشده است. هیچ ارتباط آزمایشی یا همگام‌سازی انجام نمی‌شود؛ نشانی و کلید واقعی وارد نکنید.</p>
      <div className="org-settings-actions"><Link className="org-settings-link org-settings-link--primary" href="/organization/settings">بازگشت به تنظیمات</Link></div>
    </article>
  </section>;
}
