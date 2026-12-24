import { notFound, redirect } from "next/navigation";
import { UserPanelSidebar } from "@/components/user/UserPanelSidebar";
import { customerApi, readCustomerDashboard, readFinancialActivity, readContractFundingStatus, readCustomerContractRegistration, readFinalConfirmation, readCustomerSettlement, readFinancialLifecycle, readMonthlyProgress, faCount, faDate, toman } from "@/lib/customerPanelApi";
import { fundingStatusLabel, isContractFundingId, arrearsStatusLabel, contractLifecycleLabel } from "@/lib/contractFundingData";
import { confirmationId } from "@/lib/finalConfirmationData";
import { obligationLabel } from "@/lib/monthlyProgressData";
import { cancellationLabel } from "@/lib/financialLifecycleData";
import { settlementTransferLabel } from "@/lib/customerSettlementData";
import { FinalConfirmationForm } from "./FinalConfirmationForm";
import { LiveMembership } from "./LiveMembership";
import { LiveCreditVerification } from "./LiveCreditVerification";
import { LiveLoanPlans } from "./LiveLoanPlans";
import { LiveRegisterContract } from "./LiveRegisterContract";
import { LiveProperties } from "./LiveProperties";
import { ConfiguredRentEstimate } from "@/app/user/calculator/ConfiguredRentEstimate";
import calculatorStyles from "@/app/user/calculator/page.module.css";
import propertyStyles from "@/app/user/properties/page.module.css";
import { AccountNameForm } from "./AccountNameForm";
import type { CustomerDashboard } from "@/lib/customerPanelApi";
import contractStyles from "@/app/user/contracts/page.module.css";
import paymentStyles from "@/app/user/receive-pay/page.module.css";
import accountStyles from "@/app/user/account/page.module.css";

const emptyMessage = "اطلاعات در حال حاضر در دسترس نیست. لطفاً دوباره تلاش کنید.";
const statusLabels: Record<string, string> = {
  Draft: "پیش‌نویس", Active: "فعال", Cancelled: "لغوشده", Terminated: "فسخ‌شده",
  Completed: "تکمیل‌شده", Pending: "در انتظار", Failed: "ناموفق",
  Created: "ایجادشده", Unknown: "نامشخص", ReconciliationRequired: "در انتظار تطبیق مالی", ArrearsBlocked: "مسدود به علت معوقه",
  Succeeded: "موفق", Reversed: "برگشت‌خورده", Open: "باز",
};
const statusLabel = (value: string) => Object.hasOwn(statusLabels, value) ? statusLabels[value] : "وضعیت ثبت‌شده: " + value;
function ContractList({ dashboard }: { dashboard: CustomerDashboard }) {
  const s = contractStyles;
  return <>
    <div className={s.pageHeader}><a href="/user/contracts/register" className={s.trackingButton}>ثبت قرارداد</a></div>
    <section className={s.summaryGrid}>
      <article className={s.summaryCard}><p>قراردادهای اخیر</p><strong>{faCount(dashboard.contracts.length)}</strong></article>
      <article className={s.summaryCard}><p>به عنوان مستأجر</p><strong>{faCount(dashboard.contracts.filter(c => c.role === "Tenant").length)}</strong></article>
      <article className={s.summaryCard}><p>به عنوان مالک</p><strong>{faCount(dashboard.contracts.filter(c => c.role === "Owner").length)}</strong></article>
    </section>
    <p>حداکثر ۲۰ قرارداد اخیر</p>
    <section className={s.contractList}>
      {dashboard.contracts.length === 0 && <p className={s.emptyState}>قراردادی در این حساب ثبت نشده است.</p>}
      {dashboard.contracts.map(c => <article className={s.contractCard} key={c.contractId}>
        <div className={s.contractHeader}><strong>شناسه قرارداد <bdi>{c.contractId}</bdi></strong>
          <div className={s.badgeRow}><span className={`${s.badge} ${c.role === "Tenant" ? s.badge_tenant : s.badge_owner}`}>{c.role === "Tenant" ? "مستأجر" : "مالک"}</span>
            <span className={`${s.badge} ${s.badge_ended}`}>{statusLabel(c.status)}</span></div></div>
        <div className={s.divider} />
        <p>اجاره ماهانه: <strong>{toman(c.monthlyRentRial)}</strong></p>
        {c.terms && <><p>ودیعه نقدی: <strong>{toman(c.terms.cashDepositRial)}</strong></p>
          <p>معادل رهن کامل: <strong>{toman(c.terms.fullDepositEquivalentRial)}</strong></p>
          <p>مدت قرارداد: {faCount(c.terms.termMonths)} ماه</p></>}
        <small>آخرین تغییر: {faDate(c.updatedAtUtc)}</small>
        <a href={`/user/receive-pay?contractId=${encodeURIComponent(c.contractId)}`}>وضعیت مالی قرارداد</a>
        <a href={`/user/contracts?confirmation=${encodeURIComponent(c.contractId)}`}>بررسی و تأیید نهایی قرارداد</a>
      </article>)}
    </section>
  </>;
}
async function FinalConfirmationCard({contractId}:{contractId:string}) {
  const {state,unauthorized}=await readFinalConfirmation(contractId);
  if(unauthorized) redirect("/login");
  if(!state) return <p role="status">{emptyMessage}</p>;
  const t=state.terms;
  return <section className={contractStyles.contractCard}>
    <h2>تأیید نهایی قرارداد — {state.role==="Tenant"?"مستأجر":"مالک"}</h2>
    <p>وضعیت قرارداد: {contractLifecycleLabel(state.contractStatus)}</p>
    <p>تأیید شما: {state.selfConfirmed?"ثبت شده":"ثبت نشده"}</p>
    <p>تأیید طرف مقابل: {state.otherConfirmed?"ثبت شده":"ثبت نشده"}</p>
    {t ? <>
      <p>شروع: {faCount(t.persianStartYear)}/{faCount(t.persianStartMonth)}/{faCount(t.persianStartDay)} — {faCount(t.termMonths)} ماه</p>
      <p>ودیعه نقدی: {toman(t.cashDepositRial)} · اجاره ماهانه: {toman(t.monthlyRentRial)}</p>
      <p>معادل رهن کامل: {toman(t.fullDepositEquivalentRial)}</p>
      {state.role==="Tenant" && <><p>وام تأییدشده: {toman(t.bankApprovedLoanRial)}</p><p>آورده مورد نیاز: {toman(t.tenantContributionRial)}</p></>}
      <h3>{state.role==="Tenant"?"سود بانک طبق قرارداد":"دریافتی مالک طبق قرارداد"}</h3>
      <ul>{t.schedule.map(m=><li key={m.month}>ماه {faCount(m.month)} — {faDate(m.dueAtUtc)} — {toman(m.amountRial)}</li>)}</ul>
    </> : <p>شرایط و برنامه مالی معتبر هنوز کامل نشده است.</p>}
    {state.canConfirm && state.revision ? <FinalConfirmationForm contractId={state.contractId} revision={state.revision}/> :
      <p>{!state.enabled?"ثبت تأیید نهایی هنوز فعال نشده است.":state.selfConfirmed?"تأیید شما ثبت شده؛ وضعیت فعال‌سازی از سامانه خوانده می‌شود.":"قرارداد هنوز آماده تأیید نهایی نیست."}</p>}
    <a href="/user/contracts">بازگشت به قراردادها</a>
  </section>;
}
async function CustomerMonthlyProgressCard({contractId}:{contractId:string}){
 const {state,unauthorized}=await readMonthlyProgress(contractId);
 if(unauthorized)redirect("/login");
 if(!state)return <p role="status">{emptyMessage}</p>;
 return <article className={paymentStyles.overviewCard}>
  <h2>وضعیت ماه‌به‌ماه تعهدات {state.role==="Tenant"?"مستأجر":"مالک"}</h2>
  {!state.months.length&&<p>تعهد ماهانه‌ای ثبت نشده است.</p>}
  <ol>{state.months.map(m=><li key={m.month}>
    <strong>ماه {faCount(m.month)}</strong> — {faDate(m.dueAtUtc)} — {obligationLabel(m.obligationStatus)}
    {m.closedAtUtc&&<small> · بسته‌شده: {faDate(m.closedAtUtc)}</small>}
    {m.payments.length?<ul>{m.payments.map(p=><li key={p.paymentInstructionId}>
       {toman(p.amountRial)} — {p.requiresReconciliation?"در انتظار تطبیق مالی":statusLabel(p.status)}
       {p.requiresReconciliation&&<strong> · نیازمند تطبیق مالی</strong>}
    </li>)}</ul>:<small> · دستور پرداخت مربوط به نقش شما ثبت نشده است.</small>}
  </li>)}</ol>
  <small>این داده‌ها گزارش وضعیت هستند و دریافت یا انتقال وجه ایجاد نمی‌کنند.</small>
 </article>;
}
async function CustomerLifecycleCard({contractId}:{contractId:string}) {
  const {state,unauthorized}=await readFinancialLifecycle(contractId);
  if(unauthorized)redirect("/login");
  if(!state)return <p role="status">{emptyMessage}</p>;
  return <article className={paymentStyles.overviewCard}>
    <h2>پیشرفت قرارداد و کنترل‌های مالی</h2>
    <p>ماه‌های ثبت‌شده: {faCount(state.recordedMonthCount)} · بسته‌شده: {faCount(state.closedMonthCount)} · باز: {faCount(state.unclosedMonthCount)}</p>
    {state.lastRecordedDueAtUtc&&<p>آخرین سررسید ثبت‌شده: {faDate(state.lastRecordedDueAtUtc)}</p>}
    <p>پرداخت‌های نقش شما در انتظار تطبیق: {faCount(state.ownPaymentsAwaitingReconciliationCount)}</p>
    <p>موارد پوشش مالی حل‌نشده: {faCount(state.unresolvedCoverageCount)} · بازده ازدست‌رفته محاسبه‌نشده: {faCount(state.openLostFundReturnCount)}</p>
    <p>تسویه فسخ: {cancellationLabel(state.cancellationSettlementStatus)}</p>
    {state.cancellationCompletedAtUtc&&<p>تاریخ ثبت تکمیل فسخ: {faDate(state.cancellationCompletedAtUtc)}</p>}
    <small>این شمارش‌ها فقط وضعیت ثبت‌شده را نشان می‌دهند و مجوز بلوغ، تسویه یا پرداخت نیستند.</small>
  </article>;
}
async function CustomerSettlementCard({contractId}:{contractId:string}) {
  const {state,unauthorized}=await readCustomerSettlement(contractId);
  if(unauthorized)redirect("/login");
  if(!state)return <p role="status">{emptyMessage}</p>;
  return <article className={paymentStyles.overviewCard}>
    <h2>پایان قرارداد و تسویه عادی</h2>
    <p>وضعیت قرارداد: {contractLifecycleLabel(state.contractStatus)}</p>
    <p>بازگشت اصل منابع بانک: {settlementTransferLabel(state.bankReturnStatus)}</p>
    {state.role==="Tenant"&&state.bankPrincipalRial!==null&&<p>اصل منابع بانک: {toman(state.bankPrincipalRial)}</p>}
    {state.role==="Tenant"&&state.tenantResidualStatus!==null&&<p>بازگشت مانده مستأجر: {settlementTransferLabel(state.tenantResidualStatus)}</p>}
    {state.role==="Tenant"&&state.tenantResidualRial!==null&&<p>مانده مستأجر: {toman(state.tenantResidualRial)}</p>}
    {state.completedAtUtc&&<small>زمان تکمیل تسویه: {faDate(state.completedAtUtc)}</small>}
    <small>این اطلاعات صرفاً وضعیت ثبت‌شده مالی است؛ مشاهده صفحه هیچ انتقال یا تسویه‌ای ایجاد نمی‌کند.</small>
  </article>;
}
async function ContractFundingCard({ contractId }: { contractId: string }) {
  const { state, unauthorized } = await readContractFundingStatus(contractId);
  if (unauthorized) redirect("/login");
  if (!state) return <p role="status">{emptyMessage}</p>;
  const item = state.role === "Tenant" ? state.contribution : state.ownerSettlement;
  return <article className={paymentStyles.overviewCard}>
    <h2>{state.role === "Tenant" ? "وضعیت تأمین آورده مستأجر" : "تسویه مالک در فسخ قرارداد"}</h2>
    <small>شناسه قرارداد: <bdi>{state.contractId}</bdi></small>
    <p>وضعیت قرارداد: {contractLifecycleLabel(state.contractStatus)}</p>
    {item ? <><p>مبلغ ثبت‌شده: <strong>{toman(item.amountRial)}</strong></p><p>{fundingStatusLabel(item.status)}</p>
      {item.confirmedAtUtc && <small>تاریخ تأیید: {faDate(item.confirmedAtUtc)}</small>}</> : <p>سند مالی مربوط به این مرحله هنوز ثبت نشده است.</p>}
    <small>{state.role === "Tenant" ? "این وضعیت مربوط به تأمین اولیه آورده است، نه مانده فعلی حساب." : "دریافت‌های ماهانه در پایین صفحه جداگانه نمایش داده می‌شوند."}</small>
    {state.arrears && <section>
      <h3>معوقات قرارداد</h3>
      <p>ماه‌های متوالی معوق: {state.arrears.consecutiveMissedMonths === null ? "ثبت نشده" : faCount(state.arrears.consecutiveMissedMonths)} از {faCount(3)}</p>
      <p>{arrearsStatusLabel(state.arrears.status)}</p>
      {state.arrears.status === "Available" && <>
        <p>اصل معوقه: {toman(state.arrears.principalRial)}</p>
        <p>بازده ازدست‌رفته صندوق: {toman(state.arrears.lostFundReturnRial)}</p>
        <p>جمع برآورد بازپرداخت: <strong>{toman(state.arrears.totalRial)}</strong></p>
        {state.arrears.quoteAtUtc && <small>زمان محاسبه: {faDate(state.arrears.quoteAtUtc)}؛ مبلغ هنگام تطبیق نهایی ممکن است تغییر کند.</small>}
      </>}
    </section>}
    <a href="/user/contracts">بازگشت به قراردادها</a>
  </article>;
}
async function PayList({ page, contribution, contractId }: { page: number; contractId?:string; contribution: Awaited<ReturnType<typeof readCustomerDashboard>>["contribution"] }) {
  const s = paymentStyles;
  const { activity, unauthorized } = await readFinancialActivity(page, contractId);
  if (unauthorized) redirect("/login");
  if (!activity) return <p role="status">{emptyMessage}</p>;
  return <>
    {contribution && (!contractId || contribution.contractId.toLowerCase()===contractId.toLowerCase()) && <article className={s.overviewCard}>
      <h2>آورده مورد نیاز آخرین قرارداد تأییدشده</h2>
      <p>تسهیلات تأییدشده بانک: <strong>{toman(contribution.bankApprovedLoanRial)}</strong></p>
      <p>آورده مورد نیاز مستأجر: <strong>{toman(contribution.tenantContributionRial)}</strong></p>
      <small>این مبلغ، تعهد ثبت‌شده تأمین مالی است؛ تأیید پرداخت یا مانده حساب نیست.</small>
      <small>شناسه قرارداد: <bdi>{contribution.contractId}</bdi></small>
    </article>}
    <p>{contractId?"سوابق مالی فقط برای قرارداد انتخاب‌شده نمایش داده می‌شوند.":"سوابق مالی همه قراردادهای قابل دسترسی شما نمایش داده می‌شوند."} وضعیت‌ها از سامانه مالی خوانده می‌شوند.</p>
    {activity.items.length === 0 ? <article className={s.overviewCard}>سابقه‌ای در این صفحه ثبت نشده است.</article> :
      activity.items.map(p => <article className={s.overviewCard} key={p.paymentInstructionId}>
        <div className={s.overviewTop}>
          <span className={`${s.badge} ${p.role === "Tenant" ? s.badge_payment : s.badge_receipt}`}>
            {p.role === "Tenant" ? "پرداخت سود بانک (مستأجر)" : "دریافت مالک"}
          </span><span>{p.requiresReconciliation?"نیازمند تطبیق مالی":statusLabel(p.status)}</span></div>
        <strong>{toman(p.amountRial)}</strong>
        <small>سررسید: {faDate(p.dueAtUtc)} · ماه {faCount(p.contractMonthNumber)} قرارداد</small>
        <small>آخرین تغییر: {faDate(p.updatedAtUtc)}</small>
        <small>شناسه قرارداد: <bdi>{p.contractId}</bdi></small>
      </article>)}
    <nav aria-label="صفحات دریافت و پرداخت" className={s.overviewTop}>
      {page > 1 && <a href={`/user/receive-pay?page=${page - 1}${contractId ? `&contractId=${encodeURIComponent(contractId)}` : ""}`}>صفحه قبل</a>}
      <span>صفحه {faCount(page)}</span>
      {activity.hasMore && page < 10000 && <a href={`/user/receive-pay?page=${page + 1}${contractId ? `&contractId=${encodeURIComponent(contractId)}` : ""}`}>صفحه بعد</a>}
    </nav>
  </>;
}
async function Account() {
  const s = accountStyles;
  const [response, identityResponse] = await Promise.all([customerApi("/api/v1/mobile/account"), customerApi("/api/v1/mobile/account/identity-status")]);
  if (response?.status === 401) redirect("/login");
  const account = await response?.json().catch(() => null);
  const identity = await identityResponse?.json().catch(() => null);
  if (!response?.ok || !account || (account.preferredName !== null && typeof account.preferredName !== "string"))
    return <article className={s.card} role="status">{emptyMessage}</article>;
  return <div className={s.columns}>
    <aside className={s.secondaryColumn}><section className={s.settingsCard}><h2>تنظیمات</h2>
      <div className={s.settingsList}><a className={s.settingsRow} href="/terms">قوانین و مقررات</a>
        <div className={s.divider} /><a className={s.settingsRow} href="/privacy">حریم خصوصی</a></div>
    </section></aside>
    <div className={s.primaryColumn}>
      <section className={`${s.card} ${s.profileCard}`}><h2>مشخصات حساب</h2>
        <AccountNameForm initialName={account.preferredName ?? ""} />
      </section>
      <section className={s.card}><h2>احراز هویت</h2>
        <p>{identityResponse?.ok && typeof identity?.verified === "boolean" ?
          (identity.verified ? "تطبیق شماره موبایل و کد ملی تأیید شده است." : "تطبیق شماره موبایل و کد ملی هنوز تأیید نشده است.") : emptyMessage}</p>
      </section>
    </div>
  </div>;
}
export default async function CustomerPanelPage({ params, searchParams }: { params: Promise<{ section: string }>; searchParams: Promise<{ page?: string | string[]; plansPage?: string | string[]; contractId?: string | string[]; confirmation?: string | string[] }> }) {
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true") notFound();
  const { section } = await params;
  const query = await searchParams;
  const rawPage = query.page;
  const rawPlansPage = query.plansPage;
  const plansPage = typeof rawPlansPage === "string" && /^[1-9]\d{0,4}$/.test(rawPlansPage) && Number(rawPlansPage) <= 10000 ? Number(rawPlansPage) : 1;
  const page = typeof rawPage === "string" && /^[1-9]\d{0,4}$/.test(rawPage) && Number(rawPage) <= 10000 ? Number(rawPage) : 1;
  if (section !== "contracts" && section !== "register" && section !== "plans" && section !== "membership" && section !== "credit-verification" && section !== "receive-pay" && section !== "account" && section !== "properties" && section !== "calculator") notFound();
  const dashboardResult = await readCustomerDashboard();
  if (dashboardResult.unauthorized) redirect("/user/home");
  if (dashboardResult.needsActivation) redirect("/user/home");
  if (section === "calculator") return <main className={calculatorStyles.page}><section className={calculatorStyles.mainContent}>
    <header className={calculatorStyles.header}><h1>ماشین‌حساب</h1><p>محاسبه براساس تنظیمات واقعی چارخونه</p></header>
    {dashboardResult.dashboard ? <><ConfiguredRentEstimate unit="toman" /><a className={calculatorStyles.planLink} href="/user/contracts/register/plans">مشاهده طرح‌های تأمین مالی</a><a href="/user/home">بازگشت به خانه</a></> : <p role="status">{emptyMessage}</p>}
  </section><UserPanelSidebar live section="home" /></main>;
  if (section === "properties") return <main className={propertyStyles.page}><section className={propertyStyles.mainContent}>
    <header className={propertyStyles.headerBar}><div className={propertyStyles.headerRight}><h1>املاک من</h1><p>خانه / املاک من</p></div></header>
    {dashboardResult.dashboard ? <LiveProperties page={page}/> : <p role="status">{emptyMessage}</p>}
  </section><UserPanelSidebar live section="home" /></main>;
  const trackingResult = section === "register" ? await readCustomerContractRegistration() : null;
  if (trackingResult?.unauthorized) redirect("/login");
  const s = section === "contracts" || section === "register" || section === "plans" || section === "membership" || section === "credit-verification" ? contractStyles : section === "receive-pay" ? paymentStyles : accountStyles;
  const title = section === "membership" ? "عضویت چارخونه" : section === "credit-verification" ? "اعتبارسنجی" : section === "plans" ? "طرح‌های تأمین مالی" : section === "register" ? "ثبت قرارداد" : section === "contracts" ? "قراردادها" : section === "receive-pay" ? "دریافت و پرداخت" : "حساب من";
  return <main className={s.page}><section className={s.mainContent}>
    <header className={section === "account" ? accountStyles.header : s.headerBar}><h1>{title}</h1></header>
    {section === "membership" ? (dashboardResult.dashboard ? <LiveMembership purchasePage={page} plansPage={plansPage} funding={dashboardResult.approvedFunding} /> : <p role="status">{emptyMessage}</p>) : section === "credit-verification" ? (dashboardResult.dashboard ? <LiveCreditVerification application={dashboardResult.registration?.application ?? null} /> : <p role="status">{emptyMessage}</p>) : section === "plans" ? (dashboardResult.dashboard ? <LiveLoanPlans registration={dashboardResult.registration} selectedPlan={dashboardResult.selectedPlan} /> : <p role="status">{emptyMessage}</p>) : section === "register" ? (dashboardResult.dashboard ? <LiveRegisterContract registration={dashboardResult.registration} tracking={trackingResult?.tracking ?? null} /> : <p role="status">{emptyMessage}</p>) : section === "account" ? <Account /> : section === "receive-pay" ? (query.contractId !== undefined && !isContractFundingId(query.contractId) ? <p role="status">شناسه قرارداد انتخاب‌شده معتبر نیست؛ سوابق قراردادهای دیگر نمایش داده نمی‌شود.</p> : <>{isContractFundingId(query.contractId) && <><ContractFundingCard contractId={query.contractId} /><CustomerSettlementCard contractId={query.contractId}/><CustomerLifecycleCard contractId={query.contractId}/><CustomerMonthlyProgressCard contractId={query.contractId}/></>}<PayList page={page} contractId={isContractFundingId(query.contractId)?query.contractId:undefined} contribution={dashboardResult.contribution} /></>) : dashboardResult.dashboard ?
      query.confirmation !== undefined && !confirmationId(query.confirmation) ?
      <p role="status">شناسه قرارداد برای تأیید نهایی معتبر نیست؛ وضعیت قرارداد دیگری نمایش داده نمی‌شود.</p> :
      <>{confirmationId(query.confirmation) && <FinalConfirmationCard contractId={query.confirmation}/>}<ContractList dashboard={dashboardResult.dashboard} /></> :
      <p role="status">{emptyMessage}</p>}
  </section><UserPanelSidebar live section={section === "receive-pay" ? "payments" : section === "register" || section === "plans" || section === "membership" || section === "credit-verification" ? "contracts" : section} /></main>;
}
