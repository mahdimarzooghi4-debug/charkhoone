import Link from "next/link";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { partnerRegistrationEnabled } from "@/lib/adminPartnerDirectory";
import { readAdminDashboard } from "@/lib/adminDashboard";
import { activityActionLabel, activitySectionLabel } from "@/lib/adminActivityLabels";
import { dashboardCount, dashboardRial } from "@/lib/adminDashboardValues";

export const dynamic = "force-dynamic";

function SectionTitle({ title, note }: { title: string; note: string }) {
  return <div className="admin-dashboard__section-title"><h2>{title}</h2><p>{note}</p></div>;
}

function ProductIcon({name}: {name: "users" | "cases" | "payments" | "settlement" | "arrow"}) {
  const paths = {
    users: <><circle cx="9" cy="8" r="3"/><path d="M3 19v-2a6 6 0 0 1 12 0v2M16 5a3 3 0 0 1 0 6M18 14a5 5 0 0 1 3 4v1"/></>,
    cases: <><rect x="4" y="5" width="16" height="15" rx="2"/><path d="M8 5V3h8v2M8 10h8M8 14h6"/></>,
    payments: <><rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 10h18M7 15h4"/></>,
    settlement: <><path d="M4 8h16l-4-4M20 16H4l4 4"/><path d="M20 8l-4 4M4 16l4-4"/></>,
    arrow: <path d="m15 6-6 6 6 6"/>,
  };
  return <svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">{paths[name]}</svg>;
}

function SummaryMetric({ title, note, href, value, icon }: { title: string; note: string; href: string; value: string; icon: "users" | "cases" | "payments" | "settlement" }) {
  return <Link className="admin-dashboard__metric" href={href}><div className="admin-product__metric-top"><span>{title}</span><i className="admin-product__metric-icon"><ProductIcon name={icon}/></i></div><strong>{value}</strong><div className="admin-product__metric-bottom"><small>{note}</small><ProductIcon name="arrow"/></div></Link>;
}

function ActionRow({ title, note, badge, tone, href, tall = false }: {
  title: string; note: string; badge: string; tone: string; href?: string; tall?: boolean;
}) {
  const className = "admin-dashboard__list-row" + (tall ? " admin-dashboard__list-row--tall" : "");
  const content = <>
    <span className="admin-dashboard__list-copy"><strong>{title}</strong><small>{note}</small></span>
    <span className={"admin-dashboard__pill admin-dashboard__pill--" + tone}>{badge}</span>
    {href ? <i className="admin-product__chevron"><ProductIcon name="arrow"/></i> : null}
  </>;
  return href ? <Link className={className} href={href}>{content}</Link> : <div className={className}>{content}</div>;
}

function MiniGrid({ items }: { items: readonly { label: string; value: string; href: string }[] }) {
  return <div className={"admin-dashboard__mini-grid admin-dashboard__mini-grid--" + (items.length === 4 ? "four" : "three")}>
    {items.map(item => <Link className="admin-dashboard__mini" key={item.label} href={item.href}>
      <small>{item.label}</small><strong>{item.value}</strong>
    </Link>)}
  </div>;
}

function activityTime(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "نامشخص" : new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "short", timeStyle: "short", timeZone: "Asia/Tehran",
  }).format(date);
}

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
  const canRegisterPartner = partnerRegistrationEnabled();
  const data = await readAdminDashboard();
  const metrics = [
    { title: "در انتظار تسویه شرکا", note: "بازگشت اصل بانک ثبت‌شده و تکمیل‌نشده", value: dashboardCount(data?.pendingPartnerReturns), href: "#partner-settlement", icon: "settlement" as const },
    { title: "تراکنش‌های امروز", note: "تراکنش خارجی ثبت‌شده امروز", value: dashboardCount(data?.todayTransactions), href: "/admin/payments", icon: "payments" as const },
    { title: "پرونده‌های در جریان", note: "پرونده‌های غیرنهایی پلتفرم", value: dashboardCount(data?.openCases), href: "/admin/cases", icon: "cases" as const },
    { title: "کاربران ثبت‌شده", note: "مالک و مستأجر با ثبت‌نام مستقل تأییدشده", value: dashboardCount(data?.registeredCustomers), href: "/admin/users", icon: "users" as const },
  ];
  return (
    <section className="admin-dashboard admin-dashboard--figma" data-node-id="675:43" data-name="Admin / Dashboard">
      <header className="admin-dashboard__header" data-node-id="675:45">
        <div className="admin-dashboard__quick-actions" data-node-id="675:46">
          <div className="admin-dashboard__quick-buttons">
            <Link href="/admin/payments/manual" className="admin-dashboard__button admin-dashboard__button--primary">ثبت پرداخت دستی</Link>
            <Link href={previewMode ? "/admin/partners/new" : canRegisterPartner ? "/admin/partners#register-partner" : "/admin/partners"} className="admin-dashboard__button">{previewMode || canRegisterPartner ? "افزودن همکار" : "مدیریت همکاران"}</Link>
          </div>
          <small className="admin-dashboard__action-note">{previewMode ? "پیش‌نمایش؛ بدون ثبت واقعی" : "ثبت دستی به صورت مستند در انتظار تطبیق و تأیید مالی"}</small>
        </div>
        <div className="admin-dashboard__heading" data-node-id="675:51">
          <div className="admin-product__breadcrumb">مدیریت چارخونه <i><ProductIcon name="arrow"/></i> مرور عملیات</div>
          <h1>داشبورد مدیریت</h1>
          <p>پیگیری وضعیت پرونده‌ها، پرداخت‌ها و همکاران</p>
        </div>
      </header>

      {!data ? <p className="admin-dashboard__data-note" role="alert">{previewMode ? "پیش‌نمایش طراحی؛ داده عملیاتی خوانده نمی‌شود." : "داده‌های داشبورد در دسترس نیستند. لطفاً دوباره تلاش کنید."} <a href="/admin">تلاش مجدد</a></p> : null}
      <section className="admin-dashboard__metrics" data-node-id="675:54" aria-label="شاخص‌های مدیریتی">
        {metrics.map(metric => <SummaryMetric key={metric.title} {...metric} />)}
      </section>

      <div className="admin-dashboard__two-column" data-node-id="675:71">
        <section className="admin-dashboard__panel" data-node-id="675:72" data-priority="true">
          <SectionTitle title="نیازمند اقدام" note="اولویت‌های پیگیری عملیات" />
          <div className="admin-dashboard__list">
            <ActionRow title="مغایرت مالی باز" note={dashboardCount(data?.openReconciliation) + " · پرداخت نیازمند تطبیق"} badge="مالی" tone={data?.openReconciliation ? "warning" : "neutral"} href="/admin/payments?status=ReconciliationRequired" />
            <ActionRow title="اتصال سرویس‌ها" note={data ? "وضعیت اتصال شرکا هنوز تأیید نشده است" : "نیازمند بررسی اتصال"} badge="اتصال" tone={data ? "neutral" : "danger"} href="/admin/settings/integrations" />
            <ActionRow title="پیامک ناموفق" note={dashboardCount(data?.unconfirmedOtpSends) + " · پیامک‌های ورود تأییدنشده امروز"} badge="پیامک" tone={data?.unconfirmedOtpSends ? "warning" : "neutral"} href="/admin/settings/sms" />
          </div>
        </section>
        <section className="admin-dashboard__panel" id="partner-settlement">
          <SectionTitle title="وضعیت مالی و قراردادی شرکا" note="مانده تسویه و قراردادهای نزدیک انقضا" />
          <div className="admin-dashboard__list admin-dashboard__list--partner">
            <ActionRow title="مانده در انتظار تسویه" note={dashboardRial(data?.pendingPartnerRial) + " · اصل بانک ثبت‌شده و تکمیل‌نشده"} badge="مالی" tone={data?.pendingPartnerReturns ? "warning" : "neutral"} tall href="/admin/payments" />
            <ActionRow title="قراردادهای نزدیک انقضا" note={dashboardCount(data?.expiringContracts) + " · قرارداد فعال در ۳۰ روز آینده"} badge="قرارداد" tone={data?.expiringContracts ? "warning" : "neutral"} tall href="/admin/cases" />
          </div>
        </section>
      </div>

      <section className="admin-dashboard__panel admin-dashboard__activity-panel">
        <SectionTitle title="آخرین فعالیت‌های عملیاتی" note="۱۰ فعالیت آخر ثبت‌شده" />
        <div className="admin-dashboard__table-wrap">
          <table className="admin-dashboard__activity-table" aria-label="آخرین فعالیت‌های عملیاتی">
            <thead><tr>{["رویداد", "بخش", "زمان", "وضعیت"].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
            <tbody>{data && Array.isArray(data.activities) ? data.activities.length ? data.activities.map(item => <tr key={item.id}>
              <td>{activityActionLabel(item.action)}</td><td>{activitySectionLabel(item.aggregateType)}</td><td>{activityTime(item.occurredAtUtc)}</td><td><span className="admin-product__status">ثبت‌شده</span></td>
            </tr>) : <tr><td colSpan={4} className="admin-dashboard__empty-activity">هنوز رویدادی ثبت نشده است.</td></tr> : <tr><td colSpan={4} className="admin-dashboard__empty-activity">فهرست فعالیت‌ها در دسترس نیست.</td></tr>}</tbody>
          </table>
        </div>
      </section>
      <div className="admin-dashboard__two-column admin-dashboard__two-column--compact">
        <section className="admin-dashboard__panel">
          <SectionTitle title="عملکرد مالی امروز" note="ثبت دستی، مغایرت باز و تسویه‌های تکمیل‌شده امروز" />
          <MiniGrid items={[
            {label: "پرداخت دستی", value: data?.manualToday === null ? "غیرفعال" : dashboardCount(data?.manualToday), href: "/admin/payments/manual"},
            {label: "مغایرت باز", value: dashboardCount(data?.openReconciliation), href: "/admin/payments?status=ReconciliationRequired"},
            {label: "تسویه انجام‌شده", value: dashboardCount(data?.completedToday), href: "/admin/payments"},
          ]} />
        </section>
        <section className="admin-dashboard__panel">
          <SectionTitle title="سلامت سرویس‌ها" note="وضعیت آخرین بررسی خدمات" />
          <MiniGrid items={[
            {label: "ماشین‌حساب", value: "نامشخص", href: "/admin/settings/calculator"},
            {label: "سایت", value: "مشاهده", href: "/"},
            {label: "پیامک تأییدنشده", value: dashboardCount(data?.unconfirmedOtpSends), href: "/admin/settings/sms"},
            {label: "ارتباط پنل", value: data ? "پاسخ‌گو" : "نامشخص", href: "/admin/settings/integrations"},
          ]} />
        </section>
      </div>

      <p className="admin-dashboard__data-note">صفر یعنی موردی ثبت نشده است؛ «نامشخص» یعنی اطلاعات در دسترس نیست.</p>
    </section>
  );
}
