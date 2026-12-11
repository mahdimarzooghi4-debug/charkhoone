import Link from "next/link";

// Use the committed Figma export: temporary MCP image links expire and leave a broken header icon.
const brokerageAvatar = "/brand/dashboard-avatar.png";

const actions = [
  {
    reference: "۱۴۰۵-۸۳۲۱",
    operation: "دریافت منابع پرونده",
    amount: "۶۵۰٬۰۰۰٬۰۰۰ تومان",
    due: "۱۴۰۵/۰۶/۰۸",
    status: "در انتظار تأیید",
    href: "/brokerage/cases/1405-8321",
  },
  {
    reference: "دوره شهریور ۱۴۰۵",
    operation: "انتقال سود تجمیعی به چارخونه",
    amount: "۲٬۴۶۰٬۰۰۰٬۰۰۰ تومان",
    due: "۱۴۰۵/۰۶/۰۹",
    status: "آماده انتقال",
    href: "/brokerage/receive-transfer/TRX-A4238",
  },
  {
    reference: "۱۴۰۵-۷۹۴۲",
    operation: "منابع تا سررسید مالک",
    amount: "۴۸۰٬۰۰۰٬۰۰۰ تومان",
    due: "۱۴۰۵/۰۶/۱۸",
    status: "در حال مدیریت",
    href: "/brokerage/cases/1405-7942",
  },
  {
    reference: "دوره شهریور ۱۴۰۵",
    operation: "سهم چارخونه از درآمد کارگزاری",
    amount: "۳۵٬۵۰۰٬۰۰۰ تومان",
    due: "۱۴۰۵/۰۷/۰۱",
    status: "در انتظار تسویه",
    href: "/brokerage/receive-transfer/TRX-A4088",
  },
] as const;

export default function BrokerageDashboardPage() {
  return (
    <section className="brokerage-dashboard" data-node-id="347:3" data-name="Brokerage / Dashboard">
      <header className="brokerage-dashboard__header">
        <div className="brokerage-operator">
          <div className="brokerage-operator__copy">
            <strong>مرکز عملیات</strong>
            <span>تیم چارخونه کارگزاری</span>
          </div>
          <img className="brokerage-operator__avatar" src={brokerageAvatar} alt="مرکز عملیات" width={40} height={40} />
        </div>
        <div className="brokerage-dashboard__copy">
          <h1>خانه</h1>
          <p>صف پیگیری نمونه و دسترسی به سوابق کارگزاری</p>
        </div>
      </header>

      <section className="brokerage-section">
        <h2>عملیات نمونهٔ قابل پیگیری</h2>
        <div className="brokerage-table-wrap">
          <div className="brokerage-action-table" role="table" aria-label="عملیات نیازمند اقدام">
            <div className="brokerage-action-table__row brokerage-action-table__head" role="row">
              <span role="columnheader">اقدام</span>
              <span role="columnheader">وضعیت</span>
              <span role="columnheader">سررسید</span>
              <span role="columnheader">مبلغ</span>
              <span role="columnheader">نوع عملیات</span>
              <span role="columnheader">پرونده / دوره</span>
            </div>
            {actions.map((item) => (
              <div className="brokerage-action-table__row" role="row" key={`${item.reference}-${item.operation}`}>
                <span className="brokerage-action-table__action" role="cell">
                  <Link href={item.href}>مشاهده</Link>
                </span>
                <span role="cell">
                  <span className="brokerage-badge brokerage-badge--warning">{item.status}</span>
                </span>
                <span role="cell">{item.due}</span>
                <strong role="cell">{item.amount}</strong>
                <span role="cell">{item.operation}</span>
                <strong role="cell">{item.reference}</strong>
              </div>
            ))}
          </div>
        </div>
        <Link className="brokerage-view-all" href="/brokerage/receive-transfer">
          مشاهده همه عملیات ‹
        </Link>
      </section>

      <nav className="brokerage-section" aria-label="دسترسی سریع کارگزاری">
        <Link className="brokerage-view-all" href="/brokerage/resources-profit">منابع و سود ‹</Link>
        <Link className="brokerage-view-all" href="/brokerage/settings/sync-errors">نمونهٔ خطاهای تطبیق ‹</Link>
      </nav>
    </section>
  );
}
