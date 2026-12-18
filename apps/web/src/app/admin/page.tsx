import Link from "next/link";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { partnerRegistrationEnabled } from "@/lib/adminPartnerDirectory";
import { readAdminDashboard } from "@/lib/adminDashboard";
import { dashboardCount, dashboardRial } from "@/lib/adminDashboardValues";

export const dynamic = "force-dynamic";

function SectionTitle({ title, note }: { title: string; note: string }) {
  return <div className="admin-dashboard__section-title"><h2>{title}</h2><p>{note}</p></div>;
}

function SummaryMetric({ title, note, href, value }: { title: string; note: string; href: string; value: string }) {
  return <Link className="admin-dashboard__metric" href={href}><span>{title}</span><strong>{value}</strong><small>{note}</small></Link>;
}

function ActionRow({ title, note, badge, tone, href, tall = false }: {
  title: string; note: string; badge: string; tone: string; href?: string; tall?: boolean;
}) {
  const className = "admin-dashboard__list-row" + (tall ? " admin-dashboard__list-row--tall" : "");
  const content = <>
    <span className={"admin-dashboard__pill admin-dashboard__pill--" + tone}>{badge}</span>
    <span className="admin-dashboard__list-copy"><strong>{title}</strong><small>{note}</small></span>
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
    { title: "در انتظار تسویه شرکا", note: "بازگشت اصل بانک ثبت‌شده و تکمیل‌نشده", value: dashboardCount(data?.pendingPartnerReturns), href: "#partner-settlement" },
    { title: "تراکنش‌های امروز", note: "تراکنش خارجی ثبت‌شده امروز", value: dashboardCount(data?.todayTransactions), href: "/admin/payments" },
    { title: "پرونده‌های در جریان", note: "پرونده‌های غیرنهایی پلتفرم", value: dashboardCount(data?.openCases), href: "/admin/cases" },
    { title: "کاربران ثبت‌شده", note: "مالک و مستأجر با ثبت‌نام مستقل تأییدشده", value: dashboardCount(data?.registeredCustomers), href: "/admin/users" },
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
          <h1>داشبورد</h1>
          <p>نمای عملیاتی کاربران، پرونده‌ها، پرداخت‌ها، شرکا و سرویس‌های اصلی چارخونه</p>
        </div>
      </header>

      {!data ? <p className="admin-dashboard__data-note" role="alert">{previewMode ? "پیش‌نمایش طراحی؛ داده عملیاتی خوانده نمی‌شود." : "داده‌های داشبورد در دسترس نیستند. اتصال یا مجوز سرویس را بررسی کنید."} <a href="/admin">تلاش مجدد</a></p> : null}
      <section className="admin-dashboard__metrics" data-node-id="675:54" aria-label="شاخص‌های مدیریتی">
        {metrics.map(metric => <SummaryMetric key={metric.title} {...metric} />)}
      </section>

      <div className="admin-dashboard__two-column" data-node-id="675:71">
        <section className="admin-dashboard__panel" id="partner-settlement">
          <SectionTitle title="وضعیت مالی و قراردادی شرکا" note="مانده تسویه و قراردادهای نزدیک انقضا" />
          <div className="admin-dashboard__list admin-dashboard__list--partner">
            <ActionRow title="مانده در انتظار تسویه" note={dashboardRial(data?.pendingPartnerRial) + " · اصل بانک ثبت‌شده و تکمیل‌نشده"} badge="مالی" tone={data?.pendingPartnerReturns ? "warning" : "neutral"} tall href="/admin/payments" />
            <ActionRow title="قراردادهای نزدیک انقضا" note={dashboardCount(data?.expiringContracts) + " · قرارداد فعال در ۳۰ روز آینده"} badge="قرارداد" tone={data?.expiringContracts ? "warning" : "neutral"} tall href="/admin/cases" />
          </div>
        </section>
        <section className="admin-dashboard__panel" data-node-id="675:72">
          <SectionTitle title="نیازمند اقدام" note="هشدارهای مالی و زیرساختی که تیم چارخونه باید پیگیری کند" />
          <div className="admin-dashboard__list">
            <ActionRow title="مغایرت مالی باز" note={dashboardCount(data?.openReconciliation) + " · پرداخت نیازمند تطبیق"} badge="مالی" tone={data?.openReconciliation ? "warning" : "neutral"} href="/admin/payments?status=ReconciliationRequired" />
            <ActionRow title="اتصال API" note={data ? "پاسخ داشبورد دریافت شد؛ سلامت شرکای بیرونی تأیید نشده است" : "اتصال یا مجوز نیازمند بررسی"} badge="API" tone={data ? "neutral" : "danger"} href="/admin/settings/integrations" />
            <ActionRow title="پیامک ناموفق" note={dashboardCount(data?.unconfirmedOtpSends) + " · ارسال OTP با وضعیت عدم تأیید امروز"} badge="SMS" tone={data?.unconfirmedOtpSends ? "warning" : "neutral"} href="/admin/settings/sms" />
          </div>
        </section>
      </div>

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
          <SectionTitle title="سلامت سرویس‌ها" note="وضعیت مشاهده‌شده؛ پاسخ API یا ارسال تأییدنشده به‌تنهایی تضمین سلامت نیست" />
          <MiniGrid items={[
            {label: "ماشین‌حساب", value: "نامشخص", href: "/admin/settings/calculator"},
            {label: "سایت", value: "مشاهده", href: "/"},
            {label: "پیامک تأییدنشده", value: dashboardCount(data?.unconfirmedOtpSends), href: "/admin/settings/sms"},
            {label: "API", value: data ? "پاسخ‌گو" : "نامشخص", href: "/admin/settings/integrations"},
          ]} />
        </section>
      </div>

      <section className="admin-dashboard__panel admin-dashboard__activity-panel">
        <SectionTitle title="آخرین فعالیت‌های عملیاتی" note="۱۰ رویداد آخر ثبت‌شده در تاریخچه ممیزی" />
        <div className="admin-dashboard__table-wrap">
          <table className="admin-dashboard__activity-table" aria-label="آخرین فعالیت‌های عملیاتی">
            <thead><tr>{["رویداد", "شناسه", "بخش", "زمان", "وضعیت"].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
            <tbody>{data && Array.isArray(data.activities) ? data.activities.length ? data.activities.map(item => <tr key={item.id}>
              <td>{item.action}</td><td dir="ltr"><bdi>{item.aggregateId}</bdi></td><td>{item.aggregateType}</td><td>{activityTime(item.occurredAtUtc)}</td><td>ثبت‌شده</td>
            </tr>) : <tr><td colSpan={5} className="admin-dashboard__empty-activity">هنوز رویدادی ثبت نشده است.</td></tr> : <tr><td colSpan={5} className="admin-dashboard__empty-activity">منبع رویدادهای عملیاتی در دسترس نیست.</td></tr>}</tbody>
          </table>
        </div>
      </section>
      <p className="admin-dashboard__data-note">صفر یعنی منبع داده با موفقیت خوانده شده و رکوردی مطابق شاخص یافت نشده است. «نامشخص» یعنی داده یا وضعیت قابل تأیید نیست.</p>
    </section>
  );
}
