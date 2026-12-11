import Link from "next/link";
export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl"><header className="org-settings__header"><h1>پرداخت تعهد سازمان</h1></header><article className="org-settings-card"><h2>هنوز فعال نیست</h2><p role="status">درگاه پرداخت سازمان هنوز وصل نیست. هیچ تراکنشی ایجاد نشده است.</p><Link className="org-settings-link" href="/organization/payments">بازگشت به پرداخت‌های نمونه</Link></article></section>;
}
