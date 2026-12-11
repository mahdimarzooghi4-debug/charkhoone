import Link from "next/link";
export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl"><header className="org-settings__header"><h1>ویرایش مشخصات سازمان</h1></header><article className="org-settings-card"><h2>هنوز فعال نیست</h2><p role="status">ثبت اطلاعات واقعی سازمان هنوز فعال نیست. در این پیش‌نمایش اطلاعاتی ذخیره نمی‌شود.</p><Link className="org-settings-link" href="/organization/settings">بازگشت به تنظیمات</Link></article></section>;
}
