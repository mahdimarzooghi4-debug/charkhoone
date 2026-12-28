import Link from "next/link";
import PaymentSectionNav from "./PaymentSectionNav";
import { paymentStatusFilters as statusFilters, formatPaymentStatus, formatPaymentKind, paymentStatusTone as statusTone } from "@/lib/adminPaymentLabels";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { pilotApiRequest } from "@/lib/pilotOperations";
import {confirmedPaymentPageNumber,parseConfirmedPaymentPage} from "@/lib/confirmedPaymentData";
import {ConfirmedPaymentHistory} from "@/components/partners/ConfirmedPaymentHistory";
import {
  getPilotPayments,
  isAdminPreviewMode,
  PilotApiError,
  type PilotPaymentQueueItem,
} from "@/lib/pilotOperations";

const PAGE_SIZE = 50;

type SearchParams = Promise<Record<string, string | string[] | undefined>>;

function toFaDigits(value: string) {
  return value
    .replace(/\d/g, (digit) => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)])
    .replaceAll(",", "٬")
    .replaceAll(".", "٫");
}

function formatPaymentId(_value: string) {
  return "جزئیات پرداخت";
}

function firstValue(value: string | string[] | undefined) {
  return Array.isArray(value) ? value[0] : value;
}

function parsePage(value: string | undefined) {
  const parsed = Number.parseInt(value ?? "", 10);
  return Number.isSafeInteger(parsed) && parsed > 0 && parsed <= 1_000_000 ? parsed : 1;
}

function parseStatus(value: string | undefined) {
  const normalized = value?.trim();
  return normalized && /^[A-Za-z]+$/.test(normalized) && normalized.length <= 80
    ? normalized
    : undefined;
}

function formatRial(value: string) {
  const [integerPart, fractionPart] = value.split(".", 2);
  const sign = integerPart.startsWith("-") ? "-" : "";
  const digits = sign ? integerPart.slice(1) : integerPart;
  const grouped = digits.replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  const exact = fractionPart === undefined ? `${sign}${grouped}` : `${sign}${grouped}.${fractionPart}`;
  return `${toFaDigits(exact)} ریال`;
}

function formatDateTime(value: string) {
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return value;

  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "short",
    timeStyle: "short",
    timeZone: "UTC",
  }).format(parsed);
}

function pageHref(page: number, status?: string) {
  const params = new URLSearchParams({ page: String(page) });
  if (status) params.set("status", status);
  return `/admin/payments?${params.toString()}`;
}

function isAttention(item: PilotPaymentQueueItem) {
  return (
    item.paymentStatus === "Pending" ||
    item.paymentStatus === "Unknown" ||
    item.paymentStatus === "ReconciliationRequired"
  );
}

function FailureState({ error }: { error: unknown }) {
  const pilotError = error instanceof PilotApiError ? error : null;
  const needsAuthentication = pilotError?.status === 401 || pilotError?.status === 403;

  return (
    <section className="admin-payments__table-card admin-payments__state-card" role="alert">
      <h2>فهرست پرداخت‌ها در دسترس نیست</h2>
      <p>
        {needsAuthentication
          ? "برای مشاهده پرداخت‌ها، ورود معتبر و مجوز دسترسی لازم است."
          : "پرداخت‌ها در دسترس نیستند. دوباره تلاش کنید."}
      </p>
      {needsAuthentication ? <Link href="/admin/login">ورود به پنل مدیریت</Link> : null}
    </section>
  );
}

export default async function AdminPaymentsPage({ searchParams }: { searchParams: SearchParams }) {
  const access = await readAdminPanelAccess();
  if (access.mode === "denied" || (access.mode === "staff" && !access.operations.canReadPaymentQueue))
    return <p role="alert">دسترسی تأیید نشد.</p>;
  const staffRead = access.mode === "staff";
  const query = await searchParams;
  const previewMode = isAdminPreviewMode();
  const page = parsePage(firstValue(query.page));
  const status = parseStatus(firstValue(query.status));
  const historyPage=confirmedPaymentPageNumber(query.confirmedPage);
  const canReadConfirmed=!previewMode&&!staffRead&&access.mode==="admin";
  const confirmed=canReadConfirmed&&historyPage!==null?await pilotApiRequest<unknown>("/api/v1/admin/confirmed-payments?page="+historyPage,{signal:AbortSignal.timeout(8000)})
    .then(x=>parseConfirmedPaymentPage(x,"admin",null,historyPage)).catch(()=>null):null;
  const confirmedHref=(p:number)=>"/admin/payments?"+new URLSearchParams({confirmedPage:String(p),page:String(page),...(status?{status}:{})});
  const confirmedHistory=canReadConfirmed?<ConfirmedPaymentHistory data={confirmed} scope="admin" href={confirmedHref} exportHref="/admin/payments/confirmed-export"/>:null;


  let response: Awaited<ReturnType<typeof getPilotPayments>>;
  try {
    const requestQuery = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) });
    if (status) requestQuery.set("status", status);
    response = staffRead ? await pilotApiRequest<Awaited<ReturnType<typeof getPilotPayments>>>(`/api/v1/internal-staff/operations/payments?${requestQuery}`) : await getPilotPayments(page, PAGE_SIZE, status);
  } catch (error) {
    return (
      <section className="admin-payments" data-name="Admin / Pilot Payments">
        <header className="admin-payments__header">
          {previewMode ? <span className="admin-payments__live">پیش‌نمایش آزمایشی</span> : null}
          <div className="admin-payments__heading">
            <h1>مدیریت پرداخت‌ها</h1>
            <p>{previewMode ? "پیش‌نمایش آزمایشی پرداخت‌ها" : "مشاهده وضعیت پرداخت‌ها و سوابق بررسی تراکنش‌ها"}</p>
          </div>
        </header>
        {confirmedHistory}
        <FailureState error={error} />
      </section>
    );
  }

  const items = response.items;
  const attentionCount = items.filter(isAttention).length;
  const succeededCount = items.filter((item) => item.paymentStatus === "Succeeded").length;
  const blockedOrFailedCount = items.filter(
    (item) => item.paymentStatus === "Failed" || item.paymentStatus === "ArrearsBlocked",
  ).length;
  const hasNextPage = response.hasMore === true && page < 1_000_000;

  return (
    <section className="admin-payments" data-name="Admin / Pilot Payments">
      <header className="admin-payments__header">
        {previewMode ? <span className="admin-payments__live">پیش‌نمایش آزمایشی</span> : null}
        <div className="admin-payments__heading">
          <h1>مدیریت پرداخت‌ها</h1>
          <p>{previewMode ? "اطلاعات نمونه برای بررسی رابط کاربری" : "مشاهده و پیگیری دستورهای پرداخت و آخرین نتیجه ثبت‌شده تراکنش‌ها"}</p>
        </div>
      </header>

      {!staffRead ? <PaymentSectionNav active="payments"/> : null}
      {confirmedHistory}
      <section className="admin-payments__metrics" aria-label="آمار صفحه جاری">
        <article className="admin-payments__metric">
          <span>پرداخت‌های این صفحه</span>
          <strong>{items.length.toLocaleString("fa-IR")}</strong>
          <small>تعداد نتایج صفحه جاری</small>
        </article>
        <article className="admin-payments__metric">
          <span>نیازمند توجه</span>
          <strong>{attentionCount.toLocaleString("fa-IR")}</strong>
          <small>در انتظار / نامشخص / نیازمند تطبیق</small>
        </article>
        <article className="admin-payments__metric">
          <span>پرداخت‌های موفق</span>
          <strong>{succeededCount.toLocaleString("fa-IR")}</strong>
          <small>پرداخت‌های ثبت‌شده با وضعیت موفق</small>
        </article>
        <article className="admin-payments__metric">
          <span>پرداخت‌های ناموفق یا مسدود</span>
          <strong>{blockedOrFailedCount.toLocaleString("fa-IR")}</strong>
          <small>ناموفق یا مسدود در همین صفحه</small>
        </article>
      </section>

      <section className="admin-payments__controls" aria-label="فیلتر پرداخت‌ها">
        <nav className="admin-payments__filters" aria-label="فیلتر وضعیت">
          {statusFilters.map((filter) => {
            const active = (status ?? "") === filter.value;
            return (
              <Link
                key={filter.value || "all"}
                href={pageHref(1, filter.value || undefined)}
                className={`admin-payments__filter admin-payments__filter--${active ? "active" : "neutral"}`}
                aria-current={active ? "page" : undefined}
              >
                {filter.label}
              </Link>
            );
          })}
        </nav>
        {!previewMode&&!staffRead&&<a className="admin-payments__action admin-payments__action--secondary" href={"/admin/reports/admin-payments"+(status?"?"+new URLSearchParams({status}).toString():"")}>خروجی اکسل</a>}
        <p className="admin-payments__source-note">
          {previewMode ? (status ? `فیلتر پیش‌نمایش: ${formatPaymentStatus(status)}` : "داده نمایشی مرحله آزمایش") : (status ? `وضعیت انتخاب‌شده: ${formatPaymentStatus(status)}` : "بدون فیلتر وضعیت")}
        </p>
      </section>

      <section className="admin-payments__table-card">
        <div className="admin-payments__table-wrap">
          <div className="admin-payments__table" role="table" aria-label="فهرست پرداخت‌ها">
            <div className="admin-payments__row admin-payments__row--head" role="row">
              <span role="columnheader">پرونده</span>
              <span role="columnheader">آخرین به‌روزرسانی</span>
              <span role="columnheader">نتیجه بررسی تراکنش</span>
              <span role="columnheader">وضعیت</span>
              <span role="columnheader">مبلغ (ریال)</span>
              <span role="columnheader">نوع پرداخت / ماه قرارداد</span>
              <span role="columnheader">دستور پرداخت</span>
            </div>

            {items.map((item) => (
              <div className="admin-payments__row" role="row" key={item.paymentInstructionId}>
                <span role="cell">
                  {!staffRead && item.creditApplicationId ? (
                    <Link
                      className="admin-payments__action admin-payments__action--secondary"
                      href={`/admin/cases/${item.creditApplicationId}`}
                    >
                      پرونده
                    </Link>
                  ) : (
                    <span className="admin-payments__muted">—</span>
                  )}
                </span>
                <span className="admin-payments__muted" role="cell">
                  {formatDateTime(item.updatedAtUtc)}
                </span>
                <span role="cell" title={item.externalReference ?? item.reasonCode ?? undefined}>
                  <span
                    className={`admin-payments__badge admin-payments__badge--${statusTone(
                      item.externalTransactionStatus,
                    )}`}
                  >
                    {item.externalTransactionStatus
                      ? `${item.provider || "ارائه‌دهنده نامشخص"} • ${formatPaymentStatus(item.externalTransactionStatus)}`
                      : "—"}
                  </span>
                </span>
                <span role="cell">
                  <span
                    className={`admin-payments__badge admin-payments__badge--${statusTone(
                      item.paymentStatus,
                    )}`}
                  >
                    {formatPaymentStatus(item.paymentStatus)}
                  </span>
                </span>
                <strong role="cell">{formatRial(item.amountRial)}</strong>
                <span role="cell">
                  {formatPaymentKind(item.kind)} • ماه {item.contractMonthNumber.toLocaleString("fa-IR")}
                </span>
                <strong role="cell">
                  {(!staffRead||access.mode==="staff"&&access.operations.canReadPaymentDetail===true) && !previewMode ? <Link className="admin-payments__identifier admin-payments__payment-link" href={`/admin/payments/${item.paymentInstructionId}`}><bdi>{formatPaymentId(item.paymentInstructionId)}</bdi></Link> : <bdi className="admin-payments__identifier">{formatPaymentId(item.paymentInstructionId)}</bdi>}
                </strong>
              </div>
            ))}
          </div>
        </div>

        {items.length === 0 ? (
          <div className="admin-payments__empty-state admin-payments__empty-state--compact" role="status">
            <h2>پرداختی برای نمایش وجود ندارد</h2>
            <p>{previewMode ? "در این بخش پرداخت نمایشی وجود ندارد." : "در صفحه و وضعیت انتخاب‌شده، پرداختی یافت نشد."}</p>
            {status || page > 1 ? <Link className="admin-payments__action admin-payments__action--secondary" href={pageHref(1)}>مشاهده همه پرداخت‌ها</Link> : null}
          </div>
        ) : null}

        <footer className="admin-payments__footer">
          <nav className="admin-payments__pagination" aria-label="صفحه‌بندی پرداخت‌ها">
            {page > 1 ? <Link href={pageHref(page - 1, status)}>قبلی</Link> : <span>قبلی</span>}
            <strong>{page.toLocaleString("fa-IR")}</strong>
            {hasNextPage ? <Link href={pageHref(page + 1, status)}>بعدی</Link> : <span>بعدی</span>}
          </nav>
          <p>
            صفحه {response.page.toLocaleString("fa-IR")} • حداکثر {response.pageSize.toLocaleString("fa-IR")} پرداخت
          </p>
        </footer>
      </section>
    </section>
  );
}
