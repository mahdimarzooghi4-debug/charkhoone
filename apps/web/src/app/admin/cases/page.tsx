import Link from "next/link";
import { caseStatusFilters as statusFilters, formatCaseStatus as formatStatus, formatCaseOperation, caseStatusTone as statusTone } from "@/lib/adminCaseLabels";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { pilotApiRequest } from "@/lib/pilotOperations";
import {
  getPilotCases,
  isAdminPreviewMode,
  PilotApiError,
  type PilotCaseQueueItem,
} from "@/lib/pilotOperations";

const PAGE_SIZE = 50;

type SearchParams = Promise<Record<string, string | string[] | undefined>>;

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

function formatUpdatedAt(value: string) {
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return value;

  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "short",
    timeStyle: "short",
    timeZone: "UTC",
  }).format(parsed);
}

function fundingState(item: PilotCaseQueueItem) {
  if (item.tenantContributionStatus) {
    return `سهم مستأجر: ${formatStatus(item.tenantContributionStatus)}`;
  }

  if (item.fundFreezeStatus) {
    return `تثبیت اصل سرمایه: ${formatStatus(item.fundFreezeStatus)}`;
  }

  if (item.bankApprovalStatus) {
    return `تأیید بانک: ${formatStatus(item.bankApprovalStatus)}`;
  }

  if (item.creditEligibilityStatus) {
    return `اعتبارسنجی: ${formatStatus(item.creditEligibilityStatus)}`;
  }

  return "—";
}

function pageHref(page: number, status?: string) {
  const params = new URLSearchParams({ page: String(page) });
  if (status) params.set("status", status);
  return `/admin/cases?${params.toString()}`;
}

function FailureState({ error }: { error: unknown }) {
  const pilotError = error instanceof PilotApiError ? error : null;
  const needsAuthentication = pilotError?.status === 401 || pilotError?.status === 403;

  return (
    <section className="admin-cases__table-card admin-cases__state-card" role="alert">
      <h2>داده عملیاتی در دسترس نیست</h2>
      <p>
        {needsAuthentication
          ? "برای مشاهده پرونده‌ها، ورود معتبر و مجوز دسترسی لازم است."
          : "ارتباط با سرویس پرونده‌ها برقرار نیست. دوباره تلاش کنید."}
      </p>
      <small>
        {pilotError ? `کد: ${pilotError.code} • HTTP ${pilotError.status}` : "کد: pilot_web_unexpected_error"}
      </small>
      {needsAuthentication ? <Link href="/admin/login">ورود به پنل مدیریت</Link> : null}
    </section>
  );
}

export default async function AdminCasesPage({ searchParams }: { searchParams: SearchParams }) {
  const access = await readAdminPanelAccess();
  if (access.mode === "denied" || (access.mode === "staff" && !access.operations.canReadCaseQueue))
    return <p role="alert">دسترسی تأیید نشد.</p>;
  const staffRead = access.mode === "staff";
  const query = await searchParams;
  const previewMode = isAdminPreviewMode();
  const page = parsePage(firstValue(query.page));
  const status = parseStatus(firstValue(query.status));

  let response: Awaited<ReturnType<typeof getPilotCases>>;
  try {
    const requestQuery = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) });
    if (status) requestQuery.set("status", status);
    response = staffRead ? await pilotApiRequest<Awaited<ReturnType<typeof getPilotCases>>>(`/api/v1/internal-staff/operations/cases?${requestQuery}`) : await getPilotCases(page, PAGE_SIZE, status);
  } catch (error) {
    return (
      <section className="admin-cases" data-name="Admin / Pilot Cases">
        <header className="admin-cases__header">
          <div />
          <div className="admin-cases__heading">
            <h1>مدیریت پرونده‌ها</h1>
            <p>{previewMode ? "پیش‌نمایش آزمایشی پرونده‌ها" : "مشاهده وضعیت درخواست‌ها، قراردادها و روند تأمین مالی"}</p>
          </div>
        </header>
        <FailureState error={error} />
      </section>
    );
  }

  const items = response.items;
  const reconcileCount = items.filter((item) => item.suggestedOperation !== null).length;
  const contractCount = items.filter((item) => item.contractId !== null).length;
  const fundingEvidenceCount = items.filter(
    (item) =>
      item.creditEligibilityStatus !== null ||
      item.bankApprovalStatus !== null ||
      item.fundFreezeStatus !== null ||
      item.tenantContributionStatus !== null,
  ).length;
  const hasNextPage = response.hasMore === true && page < 1_000_000;

  return (
    <section className="admin-cases" data-name="Admin / Pilot Cases">
      <header className="admin-cases__header">
        {previewMode ? <span className="admin-cases__live">پیش‌نمایش آزمایشی</span> : null}
        <div className="admin-cases__heading">
          <h1>مدیریت پرونده‌ها</h1>
          <p>{previewMode ? "اطلاعات نمونه برای بررسی رابط کاربری" : "مشاهده و پیگیری درخواست‌ها، قراردادها و روند تأمین مالی"}</p>
        </div>
      </header>

      <section className="admin-cases__metrics" aria-label="آمار صفحه جاری">
        <article className="admin-cases__metric">
          <span>پرونده‌های این صفحه</span>
          <strong>{items.length.toLocaleString("fa-IR")}</strong>
          <small>تعداد نتایج صفحه جاری</small>
        </article>
        <article className="admin-cases__metric">
          <span>دارای اقدام پیشنهادی</span>
          <strong>{reconcileCount.toLocaleString("fa-IR")}</strong>
          <small>دارای پیشنهاد پیگیری از سامانه</small>
        </article>
        <article className="admin-cases__metric">
          <span>پرونده‌های دارای قرارداد</span>
          <strong>{contractCount.toLocaleString("fa-IR")}</strong>
          <small>دارای شناسه قرارداد ثبت‌شده</small>
        </article>
        <article className="admin-cases__metric">
          <span>دارای سوابق بررسی مالی</span>
          <strong>{fundingEvidenceCount.toLocaleString("fa-IR")}</strong>
          <small>اعتبارسنجی، تأیید بانک، سرمایه یا سهم مستأجر</small>
        </article>
      </section>

      <section className="admin-cases__controls" aria-label="فیلتر پرونده‌ها">
        <nav className="admin-cases__filters" aria-label="فیلتر وضعیت">
          {statusFilters.map((filter) => {
            const active = (status ?? "") === filter.value;
            return (
              <Link
                className={`admin-cases__filter admin-cases__filter--${active ? "active" : "neutral"}`}
                href={pageHref(1, filter.value || undefined)}
                aria-current={active ? "page" : undefined}
                key={filter.value || "all"}
              >
                {filter.label}
              </Link>
            );
          })}
        </nav>
        <p className="admin-cases__source-note">
          {previewMode ? (status ? `فیلتر پیش‌نمایش: ${formatStatus(status)}` : "داده نمایشی مرحله آزمایش") : (status ? `وضعیت انتخاب‌شده: ${formatStatus(status)}` : "بدون فیلتر وضعیت")}
        </p>
      </section>

      <section className="admin-cases__table-card">
        <div className="admin-cases__table-wrap">
          <div className="admin-cases__table" role="table" aria-label="فهرست پرونده‌ها">
            <div className="admin-cases__row admin-cases__row--head" role="row">
              <span role="columnheader">عملیات</span>
              <span role="columnheader">آخرین به‌روزرسانی</span>
              <span role="columnheader">اقدام پیشنهادی</span>
              <span role="columnheader">وضعیت مالی</span>
              <span role="columnheader">وضعیت قرارداد</span>
              <span role="columnheader">وضعیت پرونده</span>
              <span role="columnheader">شناسه متقاضی و پرونده</span>
            </div>

            {items.map((item) => (
              <div className="admin-cases__row" role="row" key={item.creditApplicationId}>
                <span role="cell">
                  {staffRead && !access.operations.canReadCaseDetail ? <span>فقط مشاهده</span> : <Link
                    className="admin-cases__manage"
                    href={`/admin/cases/${item.creditApplicationId}`}
                  >
                    مشاهده جزئیات
                  </Link>}
                </span>
                <span className="admin-cases__muted" role="cell">
                  {formatUpdatedAt(item.updatedAtUtc)}
                </span>
                <span role="cell">
                  <span
                    className={`admin-cases__badge admin-cases__badge--${item.suggestedOperation ? "warning" : "neutral"}`}
                  >
                    {formatCaseOperation(item.suggestedOperation)}
                  </span>
                </span>
                <span role="cell">
                  <span
                    className={`admin-cases__badge admin-cases__badge--${statusTone(
                      item.tenantContributionStatus ??
                        item.fundFreezeStatus ??
                        item.bankApprovalStatus ??
                        item.creditEligibilityStatus,
                    )}`}
                  >
                    {fundingState(item)}
                  </span>
                </span>
                <span role="cell">
                  <span
                    className={`admin-cases__badge admin-cases__badge--${statusTone(item.contractStatus)}`}
                  >
                    {formatStatus(item.contractStatus)}
                  </span>
                </span>
                <span role="cell"><span title={item.applicationStatus} className={`admin-cases__badge admin-cases__badge--${statusTone(item.applicationStatus)}`}>{formatStatus(item.applicationStatus)}</span></span>
                <span role="cell" className="admin-cases__identifiers">
                  <bdi title={item.applicantUserId}>{item.applicantUserId}</bdi>
                  <small>پرونده: <bdi title={item.creditApplicationId}>{item.creditApplicationId}</bdi></small>
                </span>
              </div>
            ))}
          </div>
        </div>

        {items.length === 0 ? (
          <div className="admin-cases__empty" role="status">
            <strong>پرونده‌ای برای نمایش وجود ندارد</strong>
            <p>{previewMode ? "در این بخش پرونده نمایشی وجود ندارد." : "در صفحه و وضعیت انتخاب‌شده پرونده‌ای یافت نشد."}</p>
            {status || page > 1 ? <Link href={pageHref(1)}>مشاهده همه پرونده‌ها</Link> : null}
          </div>
        ) : null}

        <footer className="admin-cases__footer">
          <nav className="admin-cases__pagination" aria-label="صفحه‌بندی پرونده‌ها">
            {page > 1 ? <Link href={pageHref(page - 1, status)}>قبلی</Link> : <span>قبلی</span>}
            <strong>{page.toLocaleString("fa-IR")}</strong>
            {hasNextPage ? <Link href={pageHref(page + 1, status)}>بعدی</Link> : <span>بعدی</span>}
          </nav>
          <p>
            صفحه {response.page.toLocaleString("fa-IR")} • حداکثر {response.pageSize.toLocaleString("fa-IR")} پرونده
          </p>
        </footer>
      </section>
    </section>
  );
}
