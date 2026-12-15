import Link from "next/link";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";

export const dynamic = "force-dynamic";

const lanes = [
  { title: "صف پرونده‌ها", note: "وضعیت پرونده، مرحلهٔ فعلی و اقدام پیشنهادی را بررسی کنید.", badge: "پرونده", href: "/admin/cases" },
  { title: "تراکنش‌ها و شواهد پرداخت", note: "آخرین نتیجهٔ ثبت‌شدهٔ تراکنش‌ها و پیوند پرونده را ببینید.", badge: "پرداخت", href: "/admin/payments" },
] as const;

export default async function AdminDashboardPage() {
  const access = await readAdminPanelAccess();
  if (access.mode === "denied") return <p role="alert">دسترسی تأیید نشد.</p>;
  if (access.mode === "staff") return <section className="admin-dashboard" dir="rtl">
    <h1>داشبورد عملیات</h1><p>امکانات بر اساس اختیارات فعلی شما نمایش داده می‌شوند.</p>
    {Object.values(access.permissions).some(Boolean) ? <Link className="admin-dashboard__button" href="/admin/partners">مشاهده همکاران مجاز</Link> : null}
    {(access.operations.canReadUserDirectory || access.operations.canCreateUser) ? <Link className="admin-dashboard__button" href="/admin/users">مشاهده کاربران</Link> : null}
    {access.operations.canReadCaseQueue ? <Link className="admin-dashboard__button" href="/admin/cases">مشاهده صف پرونده‌ها</Link> : null}
    {access.operations.canReadPaymentQueue ? <Link className="admin-dashboard__button" href="/admin/payments">مشاهده صف پرداخت‌ها</Link> : null}
  </section>;
  const previewMode = isAdminPreviewMode();
  return (
    <section className="admin-dashboard" data-node-id="675:43" data-name="Admin / Dashboard">
      <header className="admin-dashboard__header">
        <div className="admin-dashboard__heading">
          <h1>داشبورد عملیات</h1>
          <p>شروع کار از صف پرونده‌ها و وضعیت تراکنش‌ها</p>
        </div>
      </header>
      <section className="admin-dashboard__panel">
        <div className="admin-dashboard__section-title">
          <h2>مسیرهای عملیاتی</h2>
          <p>{previewMode
            ? "پیش‌نمایش آزمایشی فعال است. این صف‌ها نمونه‌اند و هیچ اقدام واقعی ثبت نمی‌شود."
            : "صف‌ها فقط پس از احراز هویت اپراتور و اتصال سرویس پایلوت داده نشان می‌دهند."}</p>
        </div>
        <div className="admin-dashboard__list">
          {lanes.map((item) => (
            <Link className="admin-dashboard__list-row" href={item.href} key={item.title}>
              <span className="admin-dashboard__pill">{item.badge}</span>
              <span className="admin-dashboard__list-copy"><strong>{item.title}</strong><small>{item.note}</small></span>
            </Link>
          ))}
        </div>
      </section>
      <section className="admin-dashboard__panel">
        <div className="admin-dashboard__section-title">
          <h2>مدیریت سامانه</h2>
          <p>مدیریت حساب‌های واقعی در مسیر کاربران است؛ فعال‌سازی آن به اتصال OIDC و سرویس هویت چارخونه وابسته است.</p>
        </div>
        <div className="admin-dashboard__list">
          <Link className="admin-dashboard__button" href="/admin/settings">مشاهدهٔ تنظیمات</Link>
        </div>
      </section>
    </section>
  );
}
