"use client";

import { useState } from "react";
import { requests, sampleRequestId, type Status } from "./preview-requests";
import Link from "next/link";
import styles from "../panel.module.css";

const assets = {
  avatar: "/brand/bank-mark.svg",
  logo: "/brand/dashboard-logo.png",
  chevron: "/brand/bank-preview-chevron.svg",
  search: "/brand/bank-preview-search.svg",
  home: "/brand/bank-preview-home.svg",
  requests: "/brand/bank-preview-requests.svg",
  plans: "/brand/bank-preview-plans.svg",
  payments: "/brand/bank-preview-payments.svg",
  settings: "/brand/bank-preview-settings.svg",
  logout: "/brand/bank-preview-logout.svg",
} as const;

const statusMeta: Record<Status, { label: string; className: string; action: string; href: string }> = {
  ready: { label: "آماده بررسی بانک", className: styles.statusReady, action: "بررسی", href: "/bank/requests/1" },
  review: { label: "در حال بررسی", className: styles.statusReview, action: "بررسی", href: "/bank/requests/1" },
  approved: { label: "تأییدشده", className: styles.statusApproved, action: "مشاهده", href: "/bank/requests/1/approved" },
  rejected: { label: "ردشده", className: styles.statusRejected, action: "مشاهده", href: "/bank/requests/1/rejected" },
};

export default function BankRequestsPage() {
  const [filter, setFilter] = useState<Status | "all">("all");
  const [plan, setPlan] = useState("");
  const [query, setQuery] = useState("");
  const normalized = sampleRequestId(query.trim());
  const visible = requests.filter(row => (filter === "all" || row.status === filter) &&
    (!plan || plan === row.plan) &&
    (!normalized || sampleRequestId(`${row.applicant} ${row.contract} ${row.plan}`).includes(normalized)));
  return (
    <main className={`${styles.page} ${styles.reviewedPanel}`} data-node-id="264:160" data-name="Bank / Requests">
      <section className={styles.mainContent} data-node-id="264:161">
        <header className={styles.header} data-node-id="264:162">
          <div className={styles.userInfo} data-node-id="264:163">
            <div className={styles.userCopy}><strong data-node-id="264:165">شعبه مرکزی تهران</strong><span data-node-id="264:166">تیم چارخونه بانک</span></div>
            <img className={styles.avatar} src={assets.avatar} alt="" width={40} height={40} data-node-id="264:167" />
          </div>
          <div className={styles.headerCopy} data-node-id="264:168"><h1 data-node-id="264:169">درخواست‌های تأمین مالی</h1><p data-node-id="264:170">بررسی و مدیریت درخواست‌های ارسال‌شده به بانک</p></div>
        </header>

        <div className={styles.filterTabs} data-node-id="264:171" data-name="status-filters">
          {[["rejected", "ردشده"], ["approved", "تأییدشده"], ["review", "در حال بررسی"], ["ready", "آماده بررسی بانک"], ["all", "همه"]].map(([value, label]) => (
            <button type="button" key={value} aria-pressed={filter === value} onClick={() => setFilter(value as Status | "all")}
              className={`${styles.filterTab} ${filter === value ? styles.filterTabActive : ""}`}>
              <span className={styles.tabCount}>{requests.filter(row => value === "all" || row.status === value).length.toLocaleString("fa-IR")}</span>{label}
            </button>
          ))}
        </div>
        <div className={styles.toolbar}>
          <div className={styles.toolbarFilters}>
            <select className={styles.dropdownFilter} aria-label="طرح نمونه" value={plan} onChange={event => setPlan(event.target.value)}>
              <option value="">همهٔ طرح‌ها</option>{[...new Set(requests.map(row => row.plan))].map(item => <option key={item}>{item}</option>)}
            </select>
          </div>
          <label className={styles.searchBox}>
            <input aria-label="جستجوی پرونده‌های نمونه" type="search" value={query} onChange={event => setQuery(event.target.value)} placeholder="نام یا کد قرارداد نمونه" />
          </label>
        </div>

        <div className={styles.tableWrap} data-node-id="264:203">
          <div className={styles.requestsTable}>
            <div className={styles.requestsHeader} data-node-id="264:204"><span>اقدام</span><span>وضعیت</span><span>زمان ثبت</span><span>مبلغ درخواست</span><span>طرح</span><span>کد قرارداد</span><span>متقاضی</span></div>
            {visible.length === 0 && <p role="status">پروندهٔ نمونه‌ای پیدا نشد.</p>}
            {visible.map((request) => {
              const meta = statusMeta[request.status];
              return (
                <div className={styles.requestsRow} key={request.contract}>
                  <Link href={request.contract === "۱۴۰۵-۸۳۲۱" ? "/bank/requests/1" : `/bank/requests/sample/${sampleRequestId(request.contract)}`} className={styles.requestAction}>{meta.action}</Link>
                  <span className={`${styles.requestStatus} ${meta.className}`}>{meta.label}</span>
                  <span className={styles.requestTime}>{request.time}</span>
                  <span className={styles.amountCell}>{request.amount}</span>
                  <span>{request.plan}</span>
                  <span className={styles.contractCode}>{request.contract}</span>
                  <span className={styles.applicant}>{request.applicant}</span>
                </div>
              );
            })}
          </div>
        </div>
      </section>

      <aside className={styles.sidebar} data-node-id="264:284">
        <div className={styles.brand}><img className={styles.logo} src={assets.logo} alt="چارخونه" width={127} height={55} /><div className={styles.bankIdentity}><strong>بانک نمونه</strong><span>تیم مدیریت تسهیلات</span></div></div>
        <nav className={styles.nav} data-node-id="264:290" aria-label="منوی بانک">
          <Link href="/bank" className={styles.navItem}><span>خانه</span><img src={assets.home} alt="" width={18} height={18} /></Link>
          <Link href="/bank/requests" aria-current="page" className={`${styles.navItem} ${styles.navActive}`}><span>درخواست‌ها</span><img src={assets.requests} alt="" width={18} height={18} /></Link>
          <Link href="/bank/plans" className={styles.navItem}><span>طرح‌ها</span><img src={assets.plans} alt="" width={18} height={18} /></Link>
          <Link href="/bank/receive-pay" className={styles.navItem}><span>دریافت و پرداخت</span><img src={assets.payments} alt="" width={18} height={18} /></Link>
          <Link href="/bank/settings" className={styles.navItem}><span>تنظیمات</span><img src={assets.settings} alt="" width={18} height={18} /></Link>
          <Link href="/bank/login" className={`${styles.navItem} ${styles.logout}`}><span>خروج از حساب</span><img src={assets.logout} alt="" width={18} height={18} /></Link>
        </nav>
      </aside>
    </main>
  );
}
