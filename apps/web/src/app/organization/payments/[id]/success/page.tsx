import Link from "next/link";
export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl"><header className="org-settings__header"><h1>نتیجه پرداخت سازمان</h1></header><article className="org-settings-card"><h2>هنوز فعال نیست</h2><p role="status">این نشانی نتیجهٔ تأییدشدهٔ بانکی ندارد. هیچ پرداختی در پیش‌نمایش ثبت نشده است.</p><Link className="org-settings-link" href="/organization/payments">بازگشت به پرداخت‌های نمونه</Link></article></section>;
}
