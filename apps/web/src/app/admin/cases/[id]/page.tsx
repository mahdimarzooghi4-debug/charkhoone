import {adminBoundContributionEnabled,boundContributionOrigin,readAdminBoundContribution} from "@/lib/boundContributionApi";
import {BoundContributionCard} from "@/components/partners/BoundContributionCard";
import {structuredCollectionId} from "@/lib/structuredCollectionData";
import {structuredPayoutWebEnabled,readStructuredPayouts,structuredPayoutOrigin} from "@/lib/structuredPayoutApi";
import {StructuredPayoutScheduleCard} from "@/components/partners/StructuredPayoutSchedule";
import Link from "next/link";
import { formatCaseStatus as formatStatus, formatCaseOperation as formatOperation, caseStatusTone as tone } from "@/lib/adminCaseLabels";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { pilotApiRequest } from "@/lib/pilotOperations";
import {
  getPilotCase,
  isAdminPreviewMode,
  PilotApiError,
  type PilotCaseDetail,
  type PilotReconcileOperation,
} from "@/lib/pilotOperations";

type PageProps = {
  params: Promise<{ id: string }>;
  searchParams: Promise<Record<string, string | string[] | undefined>>;
};

function firstValue(value: string | string[] | undefined) {
  return Array.isArray(value) ? value[0] : value;
}

const auditActionLabels: Record<string, string> = {
  CaseViewed: "مشاهده پرونده",
  StateUpdated: "به‌روزرسانی وضعیت",
};

function toFaDigits(value: string) {
  return value
    .replace(/\d/g, (digit) => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)])
    .replaceAll(",", "٬")
    .replaceAll(".", "٫");
}

function formatIdentifier(value: string | null | undefined) {
  if (!value) return "—";
  if (/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)) return "ثبت‌شده";
  return toFaDigits(
    value
      .replace(/^contract-/, "قرارداد ")
      .replace(/^property-/, "ملک ")
      .replace(/^owner-/, "مالک ")
      .replace(/^plan-/, "طرح ")
      .replace(/^fund-/, "صندوق ")
      .replace(/^preview-/, "آزمایشی "),
  );
}

function formatDateTime(value: string | null | undefined) {
  if (!value) return "—";
  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return value;

  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "medium",
    timeStyle: "short",
    timeZone: "UTC",
  }).format(parsed);
}

function formatRial(value: string | number | null | undefined) {
  if (value === null || value === undefined) return "—";
  const numeric = typeof value === "number" ? value : Number(value);
  const rendered = Number.isFinite(numeric)
    ? numeric.toLocaleString("fa-IR", { maximumFractionDigits: 20 })
    : toFaDigits(String(value));
  return `${rendered} ریال`;
}

function Badge({
  children,
  value,
}: {
  children: React.ReactNode;
  value?: string | null;
}) {
  return (
    <span className={`admin-case-detail__badge admin-case-detail__badge--${tone(value)}`}>
      {children}
    </span>
  );
}

function ReconcileForm({
  applicationId,
  operation,
  previewMode,
}: {
  applicationId: string;
  operation: PilotReconcileOperation;
  previewMode: boolean;
}) {
  return (
    <form
      className="admin-case-detail__reconcile"
      action={`/admin/api/pilot/cases/${applicationId}/reconcile`}
      method="post"
    >
      <input type="hidden" name="operation" value={operation} />
      <div>
        <strong>عملیات پیشنهادی سامانه: {formatOperation(operation)}</strong>
        <p>
          {previewMode
            ? "در پیش‌نمایش، این فرم فقط ورودی نمونه را بررسی می‌کند؛ هیچ سرویسی فراخوانی نمی‌شود."
            : "این فرم فقط تلاش مجدد همان سرویس اصلی را درخواست می‌کند؛ وضعیت، مبلغ، رتبه یا نتیجه سرویس قابل ورود نیست."}
        </p>
      </div>
      <label>
        <span>دلیل پیگیری</span>
        <textarea
          name="reason"
          required
          maxLength={1000}
          rows={3}
          placeholder="مثال: پیگیری پس از دریافت‌نشدن پاسخ استعلام و بررسی مستندات موجود."
        />
      </label>
      <button className="admin-case-detail__action admin-case-detail__action--primary" type="submit">
        {previewMode ? "آزمون درخواست پیگیری (نمونه)" : "ثبت درخواست پیگیری"}
      </button>
    </form>
  );
}

function FailureState({ error, backPath }: { error: unknown; backPath: "/admin" | "/admin/cases" }) {
  const pilotError = error instanceof PilotApiError ? error : null;
  return (
    <section className="admin-case-detail__panel admin-case-detail__failure" role="alert">
      <h2>جزئیات واقعی پرونده در دسترس نیست</h2>
      <p>
        {pilotError?.status === 401 || pilotError?.status === 403
          ? "برای مشاهده جزئیات، ورود معتبر و مجوز دسترسی لازم است."
          : pilotError?.status === 404
            ? "پرونده یافت نشد."
            : "پرونده‌ها در دسترس نیستند. دوباره تلاش کنید."}
      </p>
      <Link className="admin-case-detail__back" href={backPath}>
        بازگشت
      </Link>
    </section>
  );
}

function FinancialEvidence({ item }: { item: PilotCaseDetail }) {
  return (
    <section className="admin-case-detail__panel admin-case-detail__detail-panel">
      <div className="admin-case-detail__section-heading">
        <h2>شواهد مالی</h2>
        <p>اطلاعات مالی ثبت‌شده برای این پرونده</p>
      </div>
      <div className="admin-case-detail__detail-list">
        <div className="admin-case-detail__detail-row">
          <Badge value={item.creditEligibility?.status}>
            {formatStatus(item.creditEligibility?.status)}
          </Badge>
          <div>
            <span>اعتبارسنجی</span>
            <strong>
              {item.creditEligibility
                ? `${formatRial(item.creditEligibility.maximumEligibleLoanRial)} • ${item.creditEligibility.provider}`
                : "—"}
            </strong>
          </div>
        </div>
        <div className="admin-case-detail__detail-row">
          <Badge value={item.bankApproval?.status}>{formatStatus(item.bankApproval?.status)}</Badge>
          <div>
            <span>تأیید بانک</span>
            <strong>
              {item.bankApproval
                ? `${formatRial(item.bankApproval.approvedLoanRial)} • ${item.bankApproval.provider}`
                : "—"}
            </strong>
          </div>
        </div>
        <div className="admin-case-detail__detail-row">
          <Badge value={item.fundFreeze?.status}>{formatStatus(item.fundFreeze?.status)}</Badge>
          <div>
            <span>تثبیت اصل سرمایه</span>
            <strong>{formatIdentifier(item.fundFreeze?.fundReference)}</strong>
          </div>
        </div>
        <div className="admin-case-detail__detail-row">
          <Badge value={item.tenantContributionFunding?.status}>
            {formatStatus(item.tenantContributionFunding?.status)}
          </Badge>
          <div>
            <span>سهم مستأجر</span>
            <strong>
              {item.tenantContributionFunding
                ? formatRial(item.tenantContributionFunding.amountRial)
                : "—"}
            </strong>
          </div>
        </div>
      </div>
    </section>
  );
}

export default async function AdminCaseDetailPage({ params, searchParams }: PageProps) {
  const access = await readAdminPanelAccess();
  if (access.mode === "denied" || (access.mode === "staff" && !access.operations.canReadCaseDetail))
    return <p role="alert">دسترسی تأیید نشد.</p>;
  const staffRead = access.mode === "staff";
  const backPath = access.mode === "staff" && !access.operations.canReadCaseQueue ? "/admin" : "/admin/cases";
  const { id } = await params;
  if (staffRead && !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id))
    return <p role="alert">پرونده یافت نشد.</p>;
  const query = await searchParams;

  let item: PilotCaseDetail;
  try {
    item = staffRead ? await pilotApiRequest<PilotCaseDetail>(`/api/v1/internal-staff/operations/cases/${encodeURIComponent(id)}`) : await getPilotCase(id);
  } catch (error) {
    return (
      <section className="admin-case-detail" data-name="Admin / Pilot Case Detail">
        <header className="admin-case-detail__header">
          <Link className="admin-case-detail__back" href={backPath}>
            بازگشت
          </Link>
          <div className="admin-case-detail__heading">
            <h1>جزئیات پرونده</h1>
            <p>جزئیات پرونده در دسترس نیست.</p>
          </div>
        </header>
        <FailureState error={error} backPath={backPath} />
      </section>
    );
  }

  const previewMode = isAdminPreviewMode();
  const reconcileResult = firstValue(query.reconcile);
  const payoutScope=!staffRead&&!previewMode&&structuredPayoutWebEnabled()&&structuredCollectionId(id)&&structuredCollectionId(item.creditApplicationId)&&item.creditApplicationId.toLowerCase()===id.toLowerCase()&&structuredCollectionId(item.contractId);
  const payoutSchedule=payoutScope?await readStructuredPayouts(item.contractId!):null;
  const placementScope=!staffRead&&!previewMode&&adminBoundContributionEnabled()&&structuredCollectionId(id)&&structuredCollectionId(item.creditApplicationId)&&item.creditApplicationId.toLowerCase()===id.toLowerCase()&&structuredCollectionId(item.contractId)&&structuredCollectionId(item.fundingAllocation?.id)&&item.fundingAllocation?.contractId.toLowerCase()===item.contractId.toLowerCase();
  const placement=placementScope?await readAdminBoundContribution(item.contractId!,item.fundingAllocation!.id):null;

  return (
    <section className="admin-case-detail" data-name="Admin / Pilot Case Detail">
      <header className="admin-case-detail__header">
        <Link className="admin-case-detail__back" href={backPath}>
          بازگشت
        </Link>
        <div className="admin-case-detail__heading">
          <h1>جزئیات پرونده</h1>
          <p>اطلاعات ثبت‌شده پرونده</p>
        </div>
      </header>

      {!staffRead && (reconcileResult === "error" || reconcileResult === "ok" || (previewMode && reconcileResult === "preview")) ? (
        <div
          className={`admin-case-detail__notice admin-case-detail__notice--warning`}
          role="status"
        >
          {previewMode && reconcileResult === "preview"
            ? "ورودی پیش‌نمایش معتبر است. هیچ درخواستی به سرویس بیرونی ارسال نشد و رویدادی ثبت نشد."
            : reconcileResult === "ok"
              ? "برای نتیجهٔ پیگیری، وضعیت فعلی و رویدادهای ثبت‌شدهٔ پرونده را بررسی کنید."
              : "درخواست پیگیری انجام نشد. دوباره تلاش کنید."}
        </div>
      ) : null}

      <section className="admin-case-detail__panel admin-case-detail__summary">
        <div className="admin-case-detail__section-heading">
          <h2>{previewMode ? "خلاصه پرونده نمونه" : "خلاصه پرونده"}</h2>
          <p>{previewMode ? "اطلاعات آزمایشی است و به حساب یا پرداخت واقعی مربوط نیست." : "وضعیت ثبت‌شده پرونده و اطلاعات مرتبط"}</p>
        </div>
        <div className="admin-case-detail__summary-grid">
          <article>
            <span>وضعیت پرونده</span>
            <strong>{formatStatus(item.applicationStatus)}</strong>
            <small>{formatDateTime(item.updatedAtUtc)}</small>
          </article>
          <article>
            <span>وضعیت قرارداد</span>
            <strong>{formatStatus(item.contractStatus)}</strong>
            <small>{item.contractId ? formatIdentifier(item.contractId) : "بدون قرارداد"}</small>
          </article>
          <article>
            <span>متقاضی</span>
            <strong>نام متقاضی در دسترس نیست</strong>
            <small>متقاضی پرونده</small>
          </article>
          <article>
            <span>عملیات پیشنهادی</span>
            <strong>{formatOperation(item.suggestedOperation)}</strong>
            <small>پیشنهاد ثبت‌شده سامانه</small>
          </article>
        </div>
      </section>

      <div className="admin-case-detail__columns">
        <FinancialEvidence item={item} />

        <section className="admin-case-detail__panel admin-case-detail__detail-panel">
          <div className="admin-case-detail__section-heading">
            <h2>اطلاعات مرتبط پرونده</h2>
            <p>وضعیت ثبت طرح، قرارداد، مالک و ملک</p>
          </div>
          <dl className="admin-case-detail__facts">
            <div>
              <dt>طرح</dt>
              <dd>
                {item.bankLoanPlanId
                  ? `${formatIdentifier(item.bankLoanPlanId)} • نسخه ${toFaDigits(item.bankLoanPlanVersion ?? "—")}`
                  : "—"}
              </dd>
            </div>
            <div>
              <dt>قرارداد</dt>
              <dd>{formatIdentifier(item.contractId)}</dd>
            </div>
            <div>
              <dt>مالک</dt>
              <dd>{formatIdentifier(item.ownerUserId)}</dd>
            </div>
            <div>
              <dt>ملک</dt>
              <dd>{formatIdentifier(item.propertyId)}</dd>
            </div>
          </dl>
        </section>
      </div>

      {placement?<BoundContributionCard entry={placement} placement requestPath={"/admin/cases/"+id.toLowerCase()+"/bound-placement-request"} canSubmit={!!boundContributionOrigin()} result={query.boundPlacementResult}/>:null}

      {payoutSchedule?<StructuredPayoutScheduleCard schedule={payoutSchedule} requestPath={"/admin/cases/"+id.toLowerCase()+"/structured-payout-request"} canSubmit={!!structuredPayoutOrigin()} query={query}/>:payoutScope?<section className="admin-case-detail__panel"><h2>برنامه واریز به مالک و بانک</h2><p>برنامه پرداخت تأییدشده در دسترس نیست.</p></section>:null}

      {item.fundingAllocation ? (
        <section className="admin-case-detail__panel">
          <div className="admin-case-detail__section-heading">
            <h2>تخصیص تأمین مالی</h2>
            <p>اطلاعات تخصیص ثبت‌شده؛ واحد مبالغ ریال است.</p>
          </div>
          <dl className="admin-case-detail__facts admin-case-detail__facts--grid">
            <div>
              <dt>معادل رهن کامل</dt>
              <dd>{formatRial(item.fundingAllocation.fullDepositEquivalentRial)}</dd>
            </div>
            <div>
              <dt>حداکثر تسهیلات مجاز</dt>
              <dd>{formatRial(item.fundingAllocation.maximumEligibleLoanRial)}</dd>
            </div>
            <div>
              <dt>تسهیلات تأییدشده بانک</dt>
              <dd>{formatRial(item.fundingAllocation.bankApprovedLoanRial)}</dd>
            </div>
            <div>
              <dt>سهم مستأجر</dt>
              <dd>{formatRial(item.fundingAllocation.tenantContributionRial)}</dd>
            </div>
          </dl>
        </section>
      ) : null}

      <div className="admin-case-detail__columns admin-case-detail__columns--lower">
        <section className="admin-case-detail__panel">
          <div className="admin-case-detail__section-heading">
            <h2>استعلام‌ها و بررسی‌ها</h2>
            <p>نتایج ثبت‌شده استعلام‌ها و بررسی‌ها</p>
          </div>
          {item.verificationRequests.length ? (
            <div className="admin-case-detail__timeline">
              {item.verificationRequests.map((verification) => (
                <div key={verification.id}>
                  <time>{formatDateTime(verification.updatedAtUtc)}</time>
                  <p>
                    <strong>
                      {formatOperation(verification.type)} • {formatStatus(verification.status)}
                    </strong>
                    <span>
                      {verification.provider}
                      {verification.externalReference
                        ? ` • ${verification.externalReference}`
                        : ""}
                    </span>
                  </p>
                </div>
              ))}
            </div>
          ) : (
            <div className="admin-case-detail__timeline admin-case-detail__timeline--empty">
              <p>استعلامی برای این پرونده ثبت نشده است.</p>
            </div>
          )}
        </section>

        {!staffRead ? <section className="admin-case-detail__panel">
          <div className="admin-case-detail__section-heading">
            <h2>آخرین فعالیت‌ها</h2>
            <p>جدیدترین رویدادهای ثبت‌شده پرونده</p>
          </div>
          {item.recentAuditEvents.length ? (
            <div className="admin-case-detail__timeline">
              {item.recentAuditEvents.map((event) => (
                <div key={event.id}>
                  <time>{formatDateTime(event.occurredAtUtc)}</time>
                  <p>
                    <strong>{auditActionLabels[event.action] ?? event.action}</strong>
                    <span>
                      {event.reason}
                    </span>
                  </p>
                </div>
              ))}
            </div>
          ) : (
            <div className="admin-case-detail__timeline admin-case-detail__timeline--empty">
              <p>رویدادی برای نمایش وجود ندارد.</p>
            </div>
          )}
        </section> : <p>متن رویدادهای حسابرسی در اختیار مشاهده جزئیات کارکنان قرار ندارد.</p>}
      </div>

      {!staffRead ? <section className="admin-case-detail__management" aria-label="پیگیری پرونده">
        <div className="admin-case-detail__management-copy">
          <h2>پیگیری پرونده</h2>
          <p>
            درخواست پیگیری به سرویس مسئول ارسال می‌شود. تغییر مستقیم وضعیت، مبلغ یا نتیجه بررسی مجاز نیست.
          </p>
        </div>
        {item.suggestedOperation ? (
          <ReconcileForm
            applicationId={item.creditApplicationId}
            operation={item.suggestedOperation}
            previewMode={previewMode}
          />
        ) : (
          <Badge value={item.applicationStatus}>در وضعیت فعلی عملیات پیشنهادی وجود ندارد</Badge>
        )}
      </section> : null}
    </section>
  );
}
