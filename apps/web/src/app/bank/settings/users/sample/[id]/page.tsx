import Link from "next/link";
import { notFound } from "next/navigation";
import { baseUsers } from "../../../preview-users";
import styles from "../../../../panel.module.css";

export default async function BankSampleUser({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const user = baseUsers.find(entry => entry.slug === id);
  if (!user) notFound();
  return <main className={styles.mainContent} dir="rtl">
    <Link href="/bank/settings">بازگشت به تنظیمات</Link>
    <h1>کاربر نمونهٔ {user.name}</h1>
    <dl><dt>نقش نمونه</dt><dd>{user.role}</dd><dt>وضعیت نمونه</dt><dd>{user.status}</dd><dt>شمارهٔ ماسک‌شده</dt><dd>{user.mobile}</dd></dl>
    <p>این فقط جزئیات ردیف انتخاب‌شده است؛ تغییر دسترسی واقعی در این پیش‌نمایش ممکن نیست.</p>
  </main>;
}
