import Link from "next/link";
import { notFound } from "next/navigation";
import type { OrganizationUser } from "@/components/organization/OrganizationUsersOverview";

const users: Record<string, OrganizationUser> = {
  maryam: { id: "maryam", name: "مریم محمدی", email: "maryam@org.ir", role: "مدیر پنل", access: "دسترسی کامل", lastLogin: "امروز، ۱۶:۴۲", twoFactor: "فعال", active: true },
  ali: { id: "ali", name: "علی رضایی", email: "ali@org.ir", role: "مالی", access: "پرداخت‌ها و پرونده‌ها", lastLogin: "امروز، ۱۱:۰۵", twoFactor: "فعال", active: true },
  sara: { id: "sara", name: "سارا کریمی", email: "sara@org.ir", role: "منابع انسانی", access: "پرسنل و پرونده‌ها", lastLogin: "۱۴۰۵/۰۶/۰۷", twoFactor: "فعال", active: true },
  reza: { id: "reza", name: "رضا حسینی", email: "reza@org.ir", role: "مشاهده‌گر", access: "فقط مشاهده", lastLogin: "۱۴۰۵/۰۶/۰۵", twoFactor: "غیرفعال", active: true },
};

export default async function OrganizationManageUserPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  if (!Object.hasOwn(users,id)) notFound();
  const user = users[id];
  return <section className="org-settings" dir="rtl">
    <header className="org-settings__header"><h1>{user.name} (نمونه)</h1></header>
    <article className="org-settings-card">
      <h2>{user.role}</h2><p>{user.access}</p><p role="status">تغییر نقش یا دسترسی واقعی در این پیش‌نمایش امکان‌پذیر نیست.</p>
      <Link className="org-settings-link" href="/organization/users">بازگشت به کاربران نمونه</Link>
    </article>
  </section>;
}
