import Link from "next/link";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { partnerRegistrationEnabled } from "@/lib/adminPartnerDirectory";

export const dynamic = "force-dynamic";

// The Figma values are illustration fixtures, not a live operational read model.
// Preserve each metric slot without inventing a count, amount, warning or healthy status.
const unavailable = "—";
const metrics = [
  { title: "در انتظار تسویه شرکا", note: "تسویه‌نشده با شرکای مالی" },
  { title: "تراکنش‌های امروز", note: "پرداخت و تسویه ثبت‌شده", href: "/admin/payments" },
  { title: "پرونده‌های در جریان", note: "تمام پرونده‌های باز پلتفرم", href: "/admin/cases" },
  { title: "کاربران ثبت‌شده", note: "مالک و مستأجر", href: "/admin/users" },
] as const;

const actionRows = [
  { title: "مغایرت مالی باز", note: "مشاهده صف پرداخت‌های نیازمند تطبیق", badge: "مالی", tone: "warning", href: "/admin/payments?status=ReconciliationRequired" },
  { title: "اتصال API نیازمند بررسی", note: "وضعیت اتصال هنوز به داشبورد متصل نیست", badge: "API", tone: "danger" },
  { title: "پیامک ناموفق", note: "وضعیت ارسال هنوز به داشبورد متصل نیست", badge: "SMS", tone: "warning" },
] as const;

const partnerRows = [
  { title: "مانده در انتظار تسویه", note: "اطلاعات تسویه در دسترس نیست", badge: "مالی", tone: "warning" },
  { title: "قراردادهای نزدیک انقضا", note: "اطلاعات انقضا در دسترس نیست", badge: "قرارداد", tone: "danger" },
] as const;

function SectionTitle({ title, note }: { title: string; note: string }) {
  return <div className="admin-dashboard__section-title"><h2>{title}</h2><p>{note}</p></div>;
}

function SummaryMetric({ title, note, href }: { title: string; note: string; href?: string }) {
  const content = <><span>{title}</span><strong aria-label="داده در دسترس نیست">{unavailable}</strong><small>{note}</small></>;
  return href
    ? <Link className="admin-dashboard__metric" href={href}>{content}</Link>
    : <article className="admin-dashboard__metric">{content}</article>;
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

function MiniGrid({ labels }: { labels: readonly string[] }) {
  return <div className={"admin-dashboard__mini-grid admin-dashboard__mini-grid--" + (labels.length === 4 ? "four" : "three")}>
    {labels.map(label => <div className="admin-dashboard__mini" key={label}>
      <small>{label}</small><strong aria-label="داده در دسترس نیست">{unavailable}</strong>
    </div>)}
  </div>;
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
  return (
    <section className="admin-dashboard admin-dashboard--figma" data-node-id="675:43" data-name="Admin / Dashboard">
      <header className="admin-dashboard__header" data-node-id="675:45">
        <div className="admin-dashboard__quick-actions" data-node-id="675:46">
          <div className="admin-dashboard__quick-buttons">
            {previewMode
              ? <Link href="/admin/payments/manual" className="admin-dashboard__button admin-dashboard__button--primary" aria-label="پیش‌نمایش ثبت پرداخت دستی">ثبت پرداخت دستی</Link>
              : <button type="button" className="admin-dashboard__button admin-dashboard__button--primary" disabled title="ثبت پرداخت دستی هنوز فعال نیست">ثبت پرداخت دستی</button>}
            {previewMode
              ? <Link href="/admin/partners/new" className="admin-dashboard__button" aria-label="پیش‌نمایش افزودن همکار">افزودن همکار</Link>
              : canRegisterPartner
                ? <Link href="/admin/partners" className="admin-dashboard__button">افزودن همکار</Link>
                : <button type="button" className="admin-dashboard__button" disabled title="ثبت همکار هنوز فعال نیست">افزودن همکار</button>}
          </div>
          <small className="admin-dashboard__action-note">{previewMode ? "فرم‌های نمایشی؛ بدون ثبت واقعی" : canRegisterPartner ? "ثبت پرداخت دستی غیرفعال است" : "ثبت دستی و افزودن همکار فعلاً غیرفعال‌اند"}</small>
        </div>
        <div className="admin-dashboard__heading" data-node-id="675:51">
          <h1>داشبورد</h1>
          <p>نمای عملیاتی کاربران، پرونده‌ها، پرداخت‌ها، شرکا و سرویس‌های اصلی چارخونه</p>
        </div>
      </header>

      <section className="admin-dashboard__metrics" data-node-id="675:54" aria-label="شاخص‌های مدیریتی">
        {metrics.map(metric => <SummaryMetric key={metric.title} {...metric} />)}
      </section>

      <div className="admin-dashboard__two-column" data-node-id="675:71">
        <section className="admin-dashboard__panel">
          <SectionTitle title="وضعیت مالی و قراردادی شرکا" note="مانده تسویه و قراردادهای نزدیک انقضا" />
          <div className="admin-dashboard__list admin-dashboard__list--partner">
            {partnerRows.map(row => <ActionRow key={row.title} {...row} tall />)}
          </div>
        </section>
        <section className="admin-dashboard__panel" data-node-id="675:72">
          <SectionTitle title="نیازمند اقدام" note="هشدارهای مالی و زیرساختی که تیم چارخونه باید پیگیری کند" />
          <div className="admin-dashboard__list">
            {actionRows.map(row => <ActionRow key={row.title} {...row} />)}
          </div>
        </section>
      </div>

      <div className="admin-dashboard__two-column admin-dashboard__two-column--compact">
        <section className="admin-dashboard__panel">
          <SectionTitle title="عملکرد مالی امروز" note="خلاصه تسویه، مغایرت و ثبت‌های دستی امروز" />
          <MiniGrid labels={["پرداخت دستی", "مغایرت باز", "تسویه انجام‌شده"]} />
        </section>
        <section className="admin-dashboard__panel">
          <SectionTitle title="سلامت سرویس‌ها" note="وضعیت API، پیامک، سایت و ماشین‌حساب" />
          <MiniGrid labels={["ماشین‌حساب", "سایت", "پیامک", "API"]} />
        </section>
      </div>

      <section className="admin-dashboard__panel admin-dashboard__activity-panel">
        <SectionTitle title="آخرین فعالیت‌های عملیاتی" note="آخرین رویدادهای مالی و زیرساختی ثبت‌شده در پلتفرم" />
        <div className="admin-dashboard__table-wrap">
          <table className="admin-dashboard__activity-table" aria-label="آخرین فعالیت‌های عملیاتی">
            <thead><tr>{["رویداد", "شناسه", "بخش", "زمان", "وضعیت"].map(label => <th scope="col" key={label}>{label}</th>)}</tr></thead>
            <tbody><tr><td colSpan={5} className="admin-dashboard__empty-activity">منبع رویدادهای عملیاتی هنوز به داشبورد متصل نیست.</td></tr></tbody>
          </table>
        </div>
      </section>
      <p className="admin-dashboard__data-note">{previewMode ? "پیش‌نمایش طراحی؛ " : ""}علامت «—» به معنای در دسترس نبودن داده تأییدشده است، نه مقدار صفر یا سلامت سرویس.</p>
    </section>
  );
}
