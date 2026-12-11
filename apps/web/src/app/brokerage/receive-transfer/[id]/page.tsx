import Link from "next/link";

import { notFound } from "next/navigation";
import { transactions } from "../preview-transactions";

const history = [
  { status: "دریافت شد", time: "۱۴:۲۵", title: "دریافت از سیستم کارگزاری", note: "اطلاعات تراکنش با کد کارگزاری دریافت شد." },
  { status: "بررسی موفق", time: "۱۴:۲۶", title: "بررسی با پرونده ۱۴۰۵-۸۳۲۱", note: "شماره پرونده و مبلغ با اطلاعات چارخونه بررسی شد." },
  { status: "ثبت شد", time: "۱۴:۲۶", title: "ثبت در منابع پرونده", note: "مبلغ مستأجر در منابع این پرونده ثبت شد." },
] as const;

export default async function BrokerageTransactionDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const item = transactions.find(row => row.slug === id);
  if (!item) notFound();
  const transactionInfo = [
    { label: "شناسهٔ تراکنش نمونه", value: item.slug },
    { label: "نوع تراکنش", value: item.flow },
    { label: "پرونده / دوره", value: item.caseRef },
    { label: "مسیر", value: item.route },
    { label: "وضعیت نمونه", value: item.status },
  ];
  return <section className="brokerage-transaction-detail" data-node-id="417:2">
    <header className="brokerage-transaction-detail__header">
      <Link href="/brokerage/receive-transfer">بازگشت به دریافت و انتقال</Link>
      <div><h1>جزئیات تراکنش نمونه</h1><p>همان ردیف انتخاب‌شده؛ هیچ سرویس واقعی متصل نیست.</p></div>
    </header>
    <section className="brokerage-transaction-detail__summary">
      <div className="brokerage-transaction-detail__summary-top">
        <span className={`brokerage-transfer__status brokerage-transfer__status--${item.tone}`}>{item.status}</span>
        <div><h2>{item.flow} — {item.slug}</h2><p>{item.caseRef}</p></div>
      </div>
      <div className="brokerage-transaction-detail__summary-grid">
        <article><span>مسیر انتقال</span><strong>{item.route}</strong></article>
        <article><span>مبلغ نمونه</span><strong>{item.amount}</strong></article>
        <article><span>تاریخ نمونه</span><strong>{item.date}</strong></article>
      </div>
    </section>
    <div className="brokerage-transaction-detail__middle">
      <section className="brokerage-transaction-detail__panel">
        <h2>اطلاعات تراکنش</h2>
        <div className="brokerage-transaction-detail__info-grid brokerage-transaction-detail__info-grid--three">
          {transactionInfo.map(field => <article key={field.label}><span>{field.label}</span><strong>{field.value}</strong></article>)}
        </div>
      </section>
      <section className="brokerage-transaction-detail__panel">
        <h2>سوابق تراکنش</h2>
        {item.slug === "TRX-A4271" ? <><p>تاریخچهٔ زیر صرفاً نمونه است.</p><ul>{history.map(event =>
          <li key={event.status}>{event.time} — {event.title}</li>)}</ul></> : <p>برای این ردیف نمونه، تاریخچه‌ای تعریف نشده است.</p>}
      </section>
    </div>
  </section>;
}
