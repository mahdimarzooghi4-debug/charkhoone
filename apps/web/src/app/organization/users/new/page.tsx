import Link from "next/link";
export default function UnavailablePage() {
  return <section className="org-settings" dir="rtl"><header className="org-settings__header"><h1>افزودن کاربر سازمان</h1></header><article className="org-settings-card"><h2>هنوز فعال نیست</h2><p role="status">دعوت و ایجاد حساب واقعی در پیش‌نمایش فعال نیست؛ نام یا ایمیل واقعی وارد نکنید.</p><Link className="org-settings-link" href="/organization/users">بازگشت به کاربران نمونه</Link></article></section>;
}
