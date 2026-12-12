import Link from "next/link";
import styles from "./panel.module.css";
import { requests, sampleRequestId } from "./requests/preview-requests";

const assets = {
  avatar: "/brand/bank-mark.svg",
  logo: "/brand/dashboard-logo.png",
  home: "/brand/bank-preview-home.svg",
  requests: "/brand/bank-preview-requests.svg",
  plans: "/brand/bank-preview-plans.svg",
  payments: "/brand/bank-preview-payments.svg",
  settings: "/brand/bank-preview-settings.svg",
  logout: "/brand/bank-preview-logout.svg",
} as const;

const shortcuts = [
  { href: "/bank/requests", title: "مشاهدهٔ همه درخواست‌ها", summary: "فهرست درخواست‌ها و وضعیت بررسی آن‌ها", icon: assets.requests },
  { href: "/bank/receive-pay", title: "تاریخچهٔ دریافت و پرداخت", summary: "سوابق نمونهٔ دریافت‌ها و پرداخت‌ها", icon: assets.payments },
  { href: "/bank/plans", title: "طرح‌های بانک", summary: "فهرست طرح‌های نمونهٔ تسهیلات", icon: assets.plans },
] as const;

const pendingRequests = requests.filter(row => row.status === "ready" || row.status === "review");

function Sidebar() {
  return (
    <aside className={styles.sidebar} data-node-id="260:319" data-name="sidebar-container">
      <div className={styles.brand}><img className={styles.logo} src={assets.logo} alt="چارخونه" width={127} height={55} /><div className={styles.bankIdentity}><strong>بانک نمونه</strong><span>تیم مدیریت تسهیلات</span></div></div>
      <nav className={styles.nav} data-node-id="260:328" aria-label="منوی بانک">
        <Link href="/bank" aria-current="page" className={`${styles.navItem} ${styles.navActive}`}><span>خانه</span><img src={assets.home} alt="" width={18} height={18} /></Link>
        <Link href="/bank/requests" className={styles.navItem}><span>درخواست‌ها</span><img src={assets.requests} alt="" width={18} height={18} /></Link>
        <Link href="/bank/plans" className={styles.navItem}><span>طرح‌ها</span><img src={assets.plans} alt="" width={18} height={18} /></Link>
        <Link href="/bank/receive-pay" className={styles.navItem}><span>دریافت و پرداخت</span><img src={assets.payments} alt="" width={18} height={18} /></Link>
        <Link href="/bank/settings" className={styles.navItem}><span>تنظیمات</span><img src={assets.settings} alt="" width={18} height={18} /></Link>
        <Link href="/bank/login" className={`${styles.navItem} ${styles.logout}`}><span>خروج از حساب</span><img src={assets.logout} alt="" width={18} height={18} /></Link>
      </nav>
    </aside>
  );
}

export default function BankDashboardPage() {
  return (
    <main className={`${styles.page} ${styles.reviewedPanel}`} data-node-id="260:218" data-name="Bank / Dashboard">
      <section className={styles.mainContent} data-node-id="260:219">
        <header className={styles.header} data-node-id="260:220">
          <div className={styles.userInfo} data-node-id="260:221"><div className={styles.userCopy}><strong data-node-id="260:223">شعبه مرکزی تهران</strong><span data-node-id="260:224">تیم چارخونه بانک</span></div><img className={styles.avatar} src={assets.avatar} alt="" width={40} height={40} /></div>
          <div className={styles.headerCopy} data-node-id="260:226"><h1 data-node-id="260:227">خانه</h1><p data-node-id="260:228">صف بررسی نمونه و دسترسی به سوابق بانک</p></div>
        </header>

        <section className={styles.section} data-node-id="260:248">
          <h2 className={styles.sectionTitle} data-node-id="260:249">درخواست‌های نمونهٔ نیازمند بررسی</h2>
          <div className={styles.tableWrap} data-node-id="260:250"><div className={styles.table}>
            <div className={styles.tableHeader} data-node-id="260:251"><span>اقدام</span><span>وضعیت</span><span>زمان ثبت</span><span>مبلغ درخواست</span><span>طرح</span><span>متقاضی</span></div>
            {pendingRequests.map((row) => {
              const href = row.contract === "۱۴۰۵-۸۳۲۱" ? "/bank/requests/1" : `/bank/requests/sample/${sampleRequestId(row.contract)}`;
              return <div className={styles.tableRow} key={row.contract}>
                <Link href={href} className={styles.reviewLink}>مشاهدهٔ درخواست</Link>
                <span className={styles.statusReady}>{row.status === "review" ? "در حال بررسی" : "آمادهٔ بررسی بانک"}</span>
                <span>{row.time}</span><span>{row.amount}</span><span>{row.plan}</span><span>{row.applicant}</span>
              </div>;
            })}
          </div></div>
        </section>

        <nav className={styles.section} aria-labelledby="bank-quick-links">
          <h2 className={styles.sectionTitle} id="bank-quick-links">دسترسی سریع</h2>
          <div className={styles.quickGrid}>
            {shortcuts.map(({ href, title, summary, icon }) => (
              <Link key={href} href={href} className={styles.quickCard}>
                <span className={styles.quickIcon}><img src={icon} width={20} height={20} alt="" /></span>
                <span className={styles.quickCopy}><strong>{title}</strong><small>{summary}</small></span>
                <span className={styles.quickArrow} aria-hidden="true">‹</span>
              </Link>
            ))}
          </div>
        </nav>
      </section>
      <Sidebar />
    </main>
  );
}
