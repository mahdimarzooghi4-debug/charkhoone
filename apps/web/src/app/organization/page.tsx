import Link from "next/link";
import { sampleCases } from "./cases/sample-records";

const shortcuts = [
  { title: "پرسنل بدون طرح", note: "فهرست نمونه را با فیلتر بدون طرح ببینید.", action: "مشاهده پرسنل بدون طرح", href: "/organization/personnel?filter=noplan", tone: "warning" },
  { title: "بررسی پرونده‌ها", note: "وضعیت نمونهٔ پرونده و نتیجهٔ بررسی در یک مسیر.", action: "مشاهده پرونده‌های نمونه", href: "/organization/cases", tone: "warning" },
  { title: "وضعیت پرداخت‌ها", note: "سررسید و وضعیت تعهد را در فهرست نمونه ببینید.", action: "مشاهده پرداخت‌های نمونه", href: "/organization/payments", tone: "primary" },
] as const;

export default function OrganizationDashboardPage() {
  const recentCases = sampleCases.slice(0, 3);
  return (
    <div className="org-dashboard" data-node-id="435:4">
      <header className="org-dashboard__header" data-node-id="435:131">
        <div className="org-dashboard__copy">
          <h1>خانه</h1>
          <p>پیش‌نمایش سازمان: کارهای موردنیاز و آخرین وضعیت پرونده‌های نمونه</p>
        </div>
        <div className="org-dashboard__actions">
          <Link className="org-action-button org-action-button--primary" href="/organization/personnel/new">مسیر معرفی فرد</Link>
          <Link className="org-action-button org-action-button--surface" href="/organization/bank-plans">مشاهده طرح‌ها</Link>
        </div>
      </header>

      <section className="org-two-column" data-node-id="435:157">
        <article className="org-panel">
          <div className="org-section-heading">
            <h2>مسیرهای پیگیری</h2>
            <p>به بخش موردنظر بروید؛ این صفحه آمار یا اطلاعات واقعی سازمان را نمایش نمی‌دهد.</p>
          </div>
          <div className="org-action-list">
            {shortcuts.map((item) => (
              <div className="org-action-row" key={item.href}>
                <div className="org-action-row__copy"><strong>{item.title}</strong><span>{item.note}</span></div>
                <Link href={item.href} className={`org-pill org-pill--${item.tone}`}>{item.action}</Link>
              </div>
            ))}
          </div>
        </article>

        <article className="org-panel">
          <div className="org-section-heading">
            <h2>آخرین وضعیت پرونده‌های نمونه</h2>
            <p>نمونه‌ها از فهرست پرونده‌ها آمده‌اند؛ تغییر وضعیتی انجام نمی‌شود.</p>
          </div>
          <div className="org-action-list">
            {recentCases.map((item) => (
              <div className="org-action-row" key={item.id}>
                <div className="org-action-row__copy"><strong>{item.personnel}</strong><span>{item.charkhooneh} • {item.updatedAt}</span></div>
                <Link aria-label={`مشاهده پرونده نمونه ${item.personnel}`} href={`/organization/cases/${item.id}`} className="org-pill org-pill--primary">مشاهده</Link>
              </div>
            ))}
          </div>
        </article>
      </section>
    </div>
  );
}
