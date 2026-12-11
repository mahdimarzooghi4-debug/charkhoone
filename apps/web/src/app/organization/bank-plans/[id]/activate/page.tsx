import Link from "next/link";
export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl"><header className="org-settings__header"><h1>فعال‌سازی طرح سازمان</h1></header><article className="org-settings-card"><h2>هنوز فعال نیست</h2><p role="status">ثبت تعهد و فعال‌سازی واقعی طرح هنوز راه‌اندازی نشده است. در این پیش‌نمایش، طرحی فعال نمی‌شود.</p><Link className="org-settings-link" href="/organization/bank-plans">بازگشت به طرح‌های نمونه</Link></article></section>;
}
