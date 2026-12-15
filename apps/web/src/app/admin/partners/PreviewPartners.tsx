"use client";

import Link from "next/link";
import { usePreviewRows } from "@/lib/usePreviewRows";

const filters = [
  { label: "همه", tone: "active" },
  { label: "بانک و صندوق", tone: "warning" },
  { label: "کارگزاری", tone: "neutral" },
  { label: "سازمان", tone: "neutral" },
] as const;

const partners = [
  { id: "bank-tosee-maskan", name: "بانک توسعه مسکن", type: "بانک", activeCases: "۱۱۲", connection: "API", financialStatus: "تسویه‌شده", statusTone: "success", settlement: "ماهانه" },
  { id: "fund-maskane-atiye", name: "صندوق مسکن آتیه", type: "صندوق", activeCases: "۷۸", connection: "API", financialStatus: "در انتظار تسویه", statusTone: "warning", settlement: "هفتگی" },
  { id: "brokerage-sarmaye-iranian", name: "کارگزاری سرمایه ایرانیان", type: "کارگزاری", activeCases: "۴۱", connection: "Webhook", financialStatus: "تسویه‌شده", statusTone: "success", settlement: "هفتگی" },
  { id: "org-refah-karkonan", name: "سازمان رفاه کارکنان", type: "سازمان", activeCases: "۶۳", connection: "API", financialStatus: "بدهکار", statusTone: "danger", settlement: "ماهانه" },
  { id: "bank-shahr-nemune", name: "بانک شهر نمونه", type: "بانک", activeCases: "۹۴", connection: "API", financialStatus: "تسویه‌شده", statusTone: "success", settlement: "روزانه" },
  { id: "fund-sarmayegozari-omid", name: "صندوق سرمایه‌گذاری امید", type: "صندوق", activeCases: "۲۷", connection: "فایل", financialStatus: "در انتظار تسویه", statusTone: "warning", settlement: "ماهانه" },
  { id: "brokerage-tosee-bazar", name: "کارگزاری توسعه بازار", type: "کارگزاری", activeCases: "۱۹", connection: "Webhook", financialStatus: "بدون مانده", statusTone: "neutral", settlement: "هفتگی" },
  { id: "org-nemune", name: "سازمان نمونه", type: "سازمان", activeCases: "۵۸", connection: "API", financialStatus: "تسویه‌شده", statusTone: "success", settlement: "ماهانه" },
  { id: "bank-taavon-nemune", name: "بانک تعاون نمونه", type: "بانک", activeCases: "۳۶", connection: "API", financialStatus: "در انتظار تسویه", statusTone: "warning", settlement: "ماهانه" },
  { id: "nahad-hemayati-maskan", name: "نهاد حمایتی مسکن", type: "سازمان", activeCases: "۲۲", connection: "دستی", financialStatus: "بدون مانده", statusTone: "neutral", settlement: "ماهانه" },
] as const;

export default function PreviewPartners() {
  const { status, setStatus, search, setSearch, visibleRows } = usePreviewRows(partners,
    (partner) => partner.type === "بانک" || partner.type === "صندوق" ? "بانک و صندوق" : partner.type,
    (partner) => [partner.name, partner.id, partner.type].join(" "));

  return (
    <section className="admin-partners" data-node-id="717:12" data-name="Admin / Partners">
      <header className="admin-partners__header">
        <div className="admin-partners__header-actions">
          <Link className="admin-partners__add" href="/admin/partners/new">پیش‌نمایش فرم افزودن همکار</Link>
        </div>
        <div className="admin-partners__heading">
          <h1>همکاران — پیش‌نمایش</h1>
          <p>داده‌های نمونه؛ این فهرست به حساب‌ها و قراردادهای واقعی متصل نیست.</p>
        </div>
      </header>

      <section className="admin-partners__controls" aria-label="جستجو و فیلتر همکاران">
        <div className="admin-partners__filters">
          {filters.map((filter) => (
            <button className={`admin-partners__filter admin-partners__filter--${status === filter.label ? "active" : filter.tone === "active" ? "neutral" : filter.tone}`} type="button" key={filter.label} aria-pressed={status === filter.label} onClick={() => setStatus(filter.label)}>
              {filter.label}
            </button>
          ))}
        </div>
        <label className="admin-partners__search">
          <span className="admin-partners__sr-only">جستجوی همکاران</span>
          <input type="search" value={search} onChange={(event) => setSearch(event.currentTarget.value)} placeholder="جستجو با نام همکار، شناسه یا نوع همکاری" />
        </label>
      </section>

      <section className="admin-partners__table-card">
        <div className="admin-partners__table-wrap">
          <div className="admin-partners__table" role="table" aria-label="فهرست همکاران">
            <div className="admin-partners__row admin-partners__row--head" role="row">
              <span role="columnheader">اقدام</span>
              <span role="columnheader">دوره تسویه</span>
              <span role="columnheader">وضعیت مالی</span>
              <span role="columnheader">اتصال</span>
              <span role="columnheader">پرونده فعال</span>
              <span role="columnheader">نوع همکار</span>
              <span role="columnheader">نام همکار</span>
            </div>

            {visibleRows.map((partner) => (
              <div className="admin-partners__row" role="row" key={partner.id}>
                <span role="cell">
                  <Link className="admin-partners__manage" href={`/admin/partners/${partner.id}`}>مدیریت</Link>
                </span>
                <span role="cell">{partner.settlement}</span>
                <span role="cell"><span className={`admin-partners__badge admin-partners__badge--${partner.statusTone}`}>{partner.financialStatus}</span></span>
                <strong role="cell">{partner.connection}</strong>
                <span role="cell">{partner.activeCases}</span>
                <strong className="admin-partners__type" role="cell">{partner.type}</strong>
                <strong role="cell">{partner.name}</strong>
              </div>
            ))}
          </div>
        </div>

        <footer className="admin-partners__footer">

          <p role="status">{visibleRows.length ? `نمایش ${visibleRows.length.toLocaleString("fa-IR")} همکار نمونه` : "نتیجه‌ای برای فیلتر انتخاب‌شده وجود ندارد."}</p>
        </footer>
      </section>
    </section>
  );
}
