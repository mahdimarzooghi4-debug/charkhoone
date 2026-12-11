"use client";

import { useState } from "react";
import { fundingCases, sampleId, transactions } from "./preview-fixtures";
import Link from "next/link";
import shell from "../panel.module.css";
import styles from "./page.module.css";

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

function Sidebar() {
  return <aside className={shell.sidebar}><div className={shell.brand}><img className={shell.logo} src={assets.logo} alt="چارخونه" width={127} height={55} /><div className={shell.bankIdentity}><strong>بانک نمونه</strong><span>تیم مدیریت تسهیلات</span></div></div><nav className={shell.nav}><Link href="/bank" className={shell.navItem}><span>خانه</span><img src={assets.home} alt="" /></Link><Link href="/bank/requests" className={shell.navItem}><span>درخواست‌ها</span><img src={assets.requests} alt="" /></Link><Link href="/bank/plans" className={shell.navItem}><span>طرح‌ها</span><img src={assets.plans} alt="" /></Link><Link href="/bank/receive-pay" className={`${shell.navItem} ${shell.navActive}`}><span>دریافت و پرداخت</span><img src={assets.payments} alt="" /></Link><Link href="/bank/settings" className={shell.navItem}><span>تنظیمات</span><img src={assets.settings} alt="" /></Link><Link href="/bank/login" className={`${shell.navItem} ${shell.logout}`}><span>خروج از حساب</span><img src={assets.logout} alt="" /></Link></nav></aside>;
}

function FundingAction({ request, name, amount, href }: { request:string; name:string; amount:string; href:string }) {
  return <div className={styles.actionRow}><div className={styles.actionTop}><span className={styles.caseInfo}><strong>{request}</strong><small>{name}</small></span><span className={styles.actionType}>تأمین اصل تسهیلات</span><span className={styles.actionAmount}>{amount}</span><span className={styles.readyBadge}>آماده تأمین</span><Link href={href} className={styles.primaryButton}>جزئیات نمونه</Link></div><div className={styles.checks}><span className={styles.check}><b>✓</b><span>وجه در کارگزاری همین بانک تأیید شده</span></span><span className={styles.check}><b>✓</b><span>درخواست بانک تأیید شده</span></span><span className={styles.check}><b>✓</b><span>وجه مستأجر واریز شده</span></span></div></div>;
}

export default function BankReceivePayPage() {
  const [query, setQuery] = useState("");
  const [kind, setKind] = useState("");
  const visible = transactions.filter(row => (!kind || row.type === kind) &&
    sampleId(`${row.id} ${row.caseName} ${row.type}`).includes(sampleId(query)));
  return (
    <main className={shell.page} data-node-id="278:2" data-name="Bank / Receive & Pay">
      <section className={shell.mainContent}>
        <header className={shell.header}><div className={shell.userInfo}><div className={shell.userCopy}><strong>شعبه مرکزی تهران</strong><span>تیم چارخونه بانک</span></div><img className={shell.avatar} src={assets.avatar} alt="" width={40} height={40} /></div><div className={shell.headerCopy}><h1>دریافت و پرداخت</h1><p>مدیریت و اجرای جریان‌های مالی بانک در چارخونه</p></div></header>

        <section className={styles.kpis}><div className={styles.kpi}><span>اصل تسهیلات تأمین‌شده</span><strong>۱۲۵٬۰۰۰٬۰۰۰٬۰۰۰ تومان</strong></div><div className={styles.kpi}><span>سود دریافتی این ماه</span><strong>۳٬۸۵۰٬۰۰۰٬۰۰۰ تومان</strong></div><div className={styles.kpi}><span>اصل تسهیلات تسویه‌شده</span><strong>۴۲٬۰۰۰٬۰۰۰٬۰۰۰ تومان</strong></div></section>

        <section className={styles.card}><h2>نیازمند اقدام</h2><div className={styles.divider} />{fundingCases.map(item => <FundingAction key={item.id} {...item} />)}</section>

        <section className={styles.card}><h2>عملیات سیستمی جاری</h2><div className={styles.divider} /><div className={styles.operation}><div className={styles.opLeft}><Link href="/bank/receive-pay/transaction/sample/txn-978320" className={styles.opLink}>مشاهده</Link><span className={styles.badgeSuccess}>دریافت‌شده</span></div><div className={styles.opRight}><strong>واریز سود ماهانه به بانک</strong><span>خرداد ۱۴۰۵ — ۳٬۸۵۰٬۰۰۰٬۰۰۰ تومان</span></div></div><div className={styles.operation}><div className={styles.opLeft}><Link href="/bank/receive-pay/transaction/sample/txn-983881" className={styles.opLink}>مشاهده</Link><span className={styles.badgeProcessing}>در حال پردازش</span></div><div className={styles.opRight}><strong>تسویه اصل تسهیلات</strong><span>درخواست ۱۴۰۵-۵۹۸۷ — سارا کریمی — ۵۰۰٬۰۰۰٬۰۰۰ تومان</span></div></div></section>

        <section className={`${styles.card} ${styles.revenueCard}`}><h2>تسویه سهم بانک از پرداخت مستأجر</h2><p className={styles.revenueLead}>با هر پرداخت مستأجر، چارخونه سهم ۲٪ خود را کسر می‌کند و خالص مبلغ قابل پرداخت را به بانک تسویه می‌کند.</p><div className={styles.divider} /><div className={styles.revenueGrid}><div className={styles.revenueItem}><span>پرداخت‌های مشمول این دوره</span><strong>۳٬۸۵۰٬۰۰۰٬۰۰۰ تومان</strong></div><div className={styles.revenueItem}><span>سهم چارخونه — ۲٪</span><strong>۷۷٬۰۰۰٬۰۰۰ تومان</strong></div><div className={styles.revenueItem}><span>خالص قابل تسویه به بانک</span><strong>۳٬۷۷۳٬۰۰۰٬۰۰۰ تومان</strong></div></div><div className={styles.revenueNote}>سهم چارخونه هنگام دریافت وجه از مستأجر کسر می‌شود؛ بانک خالص سهم خود را دریافت می‌کند و تسویه جداگانه‌ای از طرف بانک به چارخونه وجود ندارد.</div></section>

        <h2 className={styles.historyTitle}>تاریخچه تراکنش‌ها</h2>
        <div className={styles.historyToolbar}>
          <label className={styles.searchField}><input type="search" aria-label="جستجوی تاریخچهٔ بانکی نمونه" value={query} onChange={event => setQuery(event.target.value)} placeholder="کد تراکنش، پرونده یا نام نمونه" /></label>
          <select aria-label="نوع عملیات نمونه" value={kind} onChange={event => setKind(event.target.value)}>
            <option value="">همهٔ عملیات</option>{[...new Set(transactions.map(row => row.type))].map(type => <option key={type}>{type}</option>)}
          </select>
        </div>
        <section className={styles.tableWrap}><div className={styles.table}><div className={styles.tableHeader}><span>اقدام</span><span>وضعیت</span><span>شناسه تراکنش</span><span>تاریخ و زمان</span><span>مبلغ</span><span>پرونده</span><span>نوع عملیات</span></div>{visible.length === 0 && <p role="status">تراکنش نمونه‌ای پیدا نشد.</p>}{visible.map((row) => <div className={styles.tableRow} key={row.id}><Link href={`/bank/receive-pay/transaction/sample/${sampleId(row.id)}`} className={styles.rowAction}>جزئیات نمونه</Link><span className={`${styles.status} ${styles[row.tone]}`}>{row.status}</span><span className={styles.muted}>{row.id}</span><span className={styles.muted}>{row.date}</span><span className={styles.value}>{row.amount}</span><span className={styles.muted}>{row.caseName}</span><span className={styles.value}>{row.type}</span></div>)}</div></section>
      </section>
      <Sidebar />
    </main>
  );
}
