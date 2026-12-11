import Link from "next/link";

export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl">
    <header className="org-settings__header"><h1>ورود گروهی پرسنل</h1></header>
    <article className="org-settings-card">
      <h2>هنوز فعال نیست</h2>
      <p role="status">اتصال امن برای دریافت گروهی فراهم نشده است. این صفحه فایلی دریافت یا ذخیره نمی‌کند.</p>
      <div className="org-settings-actions"><Link className="org-settings-link org-settings-link--primary" href="/organization/personnel">بازگشت به پرسنل نمونه</Link></div>
    </article>
  </section>;
}
