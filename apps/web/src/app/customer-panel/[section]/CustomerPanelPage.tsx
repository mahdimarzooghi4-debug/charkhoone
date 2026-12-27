import {readBoundMembershipReadiness,tenantBoundContributionEnabled,boundContributionOrigin,readTenantBoundContribution} from "@/lib/boundContributionApi";
import {BoundContributionCard} from "@/components/partners/BoundContributionCard";
import { readCustomerIntake,readIntakeBankSummary } from "@/lib/customerPanelApi";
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
import LiveFinancingEstimate from "@/app/user/calculator/LiveFinancingEstimate";
import calculatorStyles from "@/app/user/calculator/page.module.css";
import propertyStyles from "@/app/user/properties/page.module.css";
import { AccountNameForm } from "./AccountNameForm";
import { AccountNationalIdForm } from "./AccountNationalIdForm";
import { AccountOrganizationLinks } from "./AccountOrganizationLinks";
import {parseAccountLinks} from "@/lib/customerOrganizationLinks";
import { AccountPhotoForm } from "./AccountPhotoForm";
import { customerAvatarDataUrl, parseCustomerNationalId } from "@/lib/customerNationalIdData";
import type { CustomerDashboard } from "@/lib/customerPanelApi";
import contractStyles from "@/app/user/contracts/page.module.css";
import paymentStyles from "@/app/user/receive-pay/page.module.css";
import accountStyles from "@/app/user/account/page.module.css";
import ui from "./LivePanel.module.css";
import { CustomerReportExport } from "./CustomerReportExport";
import { contractReport, financialReport } from "@/lib/customerReportExport";
import {readTenantStructuredCollections,structuredCollectionOrigin} from "@/lib/structuredCollectionApi";
import {StructuredCollectionScheduleCard} from "@/components/partners/StructuredCollectionSchedule";

const emptyMessage = "اطلاعات در حال حاضر در دسترس نیست. لطفاً دوباره تلاش کنید.";
const statusLabels: Record<string, string> = {
  Draft: "پیش‌نویس", Active: "فعال", Cancelled: "لغوشده", Terminated: "فسخ‌شده",
  Completed: "تکمیل‌شده", Pending: "در انتظار", Failed: "ناموفق",
  Created: "ایجادشده", Unknown: "نامشخص", ReconciliationRequired: "در انتظار تطبیق مالی", ArrearsBlocked: "مسدود به علت معوقه",
  Succeeded: "موفق", Reversed: "برگشت‌خورده", Open: "باز",
};
const statusLabel = (value: string) => Object.hasOwn(statusLabels, value) ? statusLabels[value] : "وضعیت نامشخص";
function PanelHeader({title,description,action}:{title:string;description:string;action?:{label:string;href:string}}){
 return <header className={ui.header}><div><h1>{title}</h1><p>{description}</p></div>{action&&<a className={ui.primary} href={action.href}>{action.label}</a>}</header>;
}
function Stat({label,value,hint}:{label:string;value:number;hint?:string}){return <article className={ui.stat}><span>{label}</span><strong>{faCount(value)}</strong>{hint&&<small>{hint}</small>}</article>}
function Empty({title,detail,action,icon="/brand/dashboard-quick-file.svg"}:{title:string;detail:string;action?:{label:string;href:string};icon?:string}){return <article className={ui.empty}><img src={icon} alt=""/><div className={ui.emptyBody}><strong>{title}</strong><p>{detail}</p></div>{action&&<a className={ui.primary} href={action.href}>{action.label}</a>}</article>}
function ContractList({ dashboard,roleFilter,statusFilter }: { dashboard: CustomerDashboard;roleFilter?:string|string[];statusFilter?:string|string[] }) {
  const s = contractStyles;
  const role=roleFilter==="Tenant"||roleFilter==="Owner"?roleFilter:"all";
  const state=statusFilter==="Active"||statusFilter==="Other"?statusFilter:"all";
  const url=(r:string,st:string)=>"/user/contracts?"+new URLSearchParams({role:r,state:st}).toString();
  const visible=dashboard.contracts.filter(c=>(role==="all"||c.role===role)&&(state==="all"||(state==="Active"?c.status==="Active":c.status!=="Active")));
  return <>
    <section className={ui.stats} aria-label="خلاصه ۲۰ قرارداد اخیر">
      <Stat label="قراردادهای اخیر" value={dashboard.contracts.length} hint="حداکثر ۲۰ قرارداد"/>
      <Stat label="قراردادهای فعال" value={dashboard.contracts.filter(c=>c.status==="Active").length} hint="از قراردادهای اخیر"/>
      <Stat label="به‌عنوان مستأجر" value={dashboard.contracts.filter(c=>c.role==="Tenant").length}/>
      <Stat label="به‌عنوان مالک" value={dashboard.contracts.filter(c=>c.role==="Owner").length}/>
    </section>
    <section className={ui.section}><div className={ui.sectionHead}><h2 className={ui.title}>فهرست قراردادها</h2><small>از ۲۰ قرارداد اخیر</small></div>
      <nav className={ui.filters} aria-label="فیلتر نقش قرارداد">{[["all","همه نقش‌ها"],["Tenant","مستأجر"],["Owner","مالک"]].map(([value,label])=><a key={value} className={`${ui.filter} ${role===value?ui.selected:""}`} aria-current={role===value?"true":undefined} href={url(value,state)}>{label}</a>)}</nav>
      <nav className={ui.filters} aria-label="فیلتر وضعیت قرارداد">{[["all","همه وضعیت‌ها"],["Active","فعال"],["Other","سایر وضعیت‌ها"]].map(([value,label])=><a key={value} className={`${ui.filter} ${state===value?ui.selected:""}`} aria-current={state===value?"true":undefined} href={url(role,value)}>{label}</a>)}</nav>
      <CustomerReportExport report={contractReport(visible,`آخرین ۲۰ قرارداد قابل دسترسی؛ نقش: ${role==="Tenant"?"مستأجر":role==="Owner"?"مالک":"همه"}؛ وضعیت: ${state==="Active"?"فعال":state==="Other"?"سایر وضعیت‌ها":"همه"}`,contractLifecycleLabel)}/>
      {visible.length===0?<Empty title={dashboard.contracts.length===0?"هنوز قراردادی ثبت نشده است":"قراردادی در این فیلتر نیست"} detail={dashboard.contracts.length===0?"برای شروع، فایل PDF اصلی قرارداد خودنویس خود را بررسی کنید.":"فیلترهای نقش یا وضعیت را تغییر دهید."} action={dashboard.contracts.length===0?{label:"ثبت قرارداد",href:"/user/contracts/register"}:{label:"نمایش همه",href:"/user/contracts"}}/>:visible.map(c => <article className={s.contractCard} key={c.contractId}>
        <div className={s.contractHeader}><strong>قرارداد <bdi>{c.contractId.slice(0,8)}</bdi></strong>
          <div className={s.badgeRow}><span className={`${s.badge} ${c.role === "Tenant" ? s.badge_tenant : s.badge_owner}`}>{c.role === "Tenant" ? "مستأجر" : "مالک"}</span>
            <span className={`${ui.badge} ${c.status==="Active"?"":ui.warn}`}>{contractLifecycleLabel(c.status)}</span></div></div>
        <div className={s.divider} />
        <p>اجاره ماهانه: <strong>{toman(c.monthlyRentRial)}</strong></p>
        {c.terms && <><p>ودیعه نقدی: <strong>{toman(c.terms.cashDepositRial)}</strong></p>
          <p>معادل رهن کامل: <strong>{toman(c.terms.fullDepositEquivalentRial)}</strong></p>
          <p>مدت قرارداد: {faCount(c.terms.termMonths)} ماه</p></>}
        <small>آخرین تغییر: {faDate(c.updatedAtUtc)}</small><div className={ui.actions}>
        <a className={ui.secondary} href={`/user/receive-pay?contractId=${encodeURIComponent(c.contractId)}`}>وضعیت مالی قرارداد</a>
        <a className={ui.primary} href={`/user/contracts?confirmation=${encodeURIComponent(c.contractId)}`}>بررسی و تأیید نهایی قرارداد</a></div>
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
      <p>{!state.enabled?"ثبت تأیید نهایی هنوز فعال نشده است.":state.selfConfirmed?"تأیید شما ثبت شده است.":"قرارداد هنوز آماده تأیید نهایی نیست."}</p>}
    <a href="/user/contracts">بازگشت به قراردادها</a>
  </section>;
}
async function CustomerStructuredCollectionCard({contractId,query}:{contractId:string;query:{collectionMonth?:string|string[];collectionResult?:string|string[]}}){
 const schedule=await readTenantStructuredCollections(contractId);
 return schedule?<StructuredCollectionScheduleCard schedule={schedule} scope="tenant" requestPath="/user/receive-pay/structured-collection-request" canSubmit={!!structuredCollectionOrigin()} query={query}/>:null;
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
    </li>)}</ul>:<small> · پرداختی برای شما ثبت نشده است.</small>}
  </li>)}</ol>
 </article>;
}
async function CustomerLifecycleCard({contractId}:{contractId:string}) {
  const {state,unauthorized}=await readFinancialLifecycle(contractId);
  if(unauthorized)redirect("/login");
  if(!state)return <p role="status">{emptyMessage}</p>;
  return <article className={paymentStyles.overviewCard}>
    <h2>پیشرفت قرارداد</h2>
    <p>ماه‌های ثبت‌شده: {faCount(state.recordedMonthCount)} · بسته‌شده: {faCount(state.closedMonthCount)} · باز: {faCount(state.unclosedMonthCount)}</p>
    {state.lastRecordedDueAtUtc&&<p>آخرین سررسید ثبت‌شده: {faDate(state.lastRecordedDueAtUtc)}</p>}
    <p>پرداخت‌های نقش شما در انتظار تطبیق: {faCount(state.ownPaymentsAwaitingReconciliationCount)}</p>
    <p>موارد پوشش مالی حل‌نشده: {faCount(state.unresolvedCoverageCount)} · بازده ازدست‌رفته محاسبه‌نشده: {faCount(state.openLostFundReturnCount)}</p>
    <p>تسویه فسخ: {cancellationLabel(state.cancellationSettlementStatus)}</p>
    {state.cancellationCompletedAtUtc&&<p>تاریخ ثبت تکمیل فسخ: {faDate(state.cancellationCompletedAtUtc)}</p>}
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
      
    </article>}
    <section className={ui.stats} aria-label="خلاصه سوابق این صفحه">
      <Stat label="تمام سوابق" value={activity.items.length} hint="در همین صفحه"/>
      <Stat label="پرداخت‌های مستأجر" value={activity.items.filter(p=>p.role==="Tenant").length} hint="دستورهای سود بانک"/>
      <Stat label="دریافت‌های مالک" value={activity.items.filter(p=>p.role==="Owner").length} hint="دستورهای دریافت"/>
      <Stat label="نیازمند تطبیق مالی" value={activity.items.filter(p=>p.requiresReconciliation).length} hint="از همین سوابق"/>
    </section>
    <section className={ui.section}><div className={ui.sectionHead}><h2 className={ui.title}>سوابق دریافت و پرداخت</h2>{contractId&&<a className={ui.secondary} href="/user/receive-pay">همه قراردادها</a>}</div>
    <p className={ui.notice}>{contractId?"سوابق مالی فقط برای قرارداد انتخاب‌شده نمایش داده می‌شوند.":"سوابق مالی قراردادهای شما نمایش داده می‌شوند."}</p>
    <CustomerReportExport report={financialReport(activity.items,`سوابق همین صفحه (${faCount(page)})؛ ${contractId?`قرارداد ${contractId}`:"همه قراردادهای قابل دسترسی"}`,statusLabel)}/>
    {activity.items.length === 0 ? <Empty title="سابقه مالی در این صفحه ثبت نشده است" detail="پس از ثبت تعهد مالی، سوابق اینجا نمایش داده می‌شوند." icon="/brand/dashboard-nav-card.svg" action={{label:"مشاهده قراردادها",href:"/user/contracts"}}/> :
      <div className={ui.tableWrap}><table className={ui.table}><thead><tr><th>نوع</th><th>مبلغ</th><th>سررسید</th><th>وضعیت</th><th>قرارداد</th></tr></thead><tbody>
      {activity.items.map(p => <tr key={p.paymentInstructionId+":"+p.kind}><td><span className={`${ui.badge} ${p.role==="Tenant"?ui.warn:""}`}>{p.role==="Tenant"?"پرداخت سود بانک":"دریافت مالک"}</span></td><td><strong>{toman(p.amountRial)}</strong></td><td>{faDate(p.dueAtUtc)}<br/><small>ماه {faCount(p.contractMonthNumber)}</small></td><td>{p.requiresReconciliation?"نیازمند تطبیق مالی":statusLabel(p.status)}<br/><small>تغییر: {faDate(p.updatedAtUtc)}</small></td><td><a href={`/user/receive-pay?contractId=${encodeURIComponent(p.contractId)}`}><bdi>{p.contractId.slice(0,8)}</bdi></a></td></tr>)}
      </tbody></table></div>}
    {(page>1||activity.hasMore)&&<nav aria-label="صفحات دریافت و پرداخت" className={ui.pagination}>
      {page > 1 && <a href={`/user/receive-pay?page=${page - 1}${contractId ? `&contractId=${encodeURIComponent(contractId)}` : ""}`}>صفحه قبل</a>}
      <span>صفحه {faCount(page)}</span>
      {activity.hasMore && page < 10000 && <a href={`/user/receive-pay?page=${page + 1}${contractId ? `&contractId=${encodeURIComponent(contractId)}` : ""}`}>صفحه بعد</a>}
    </nav>}</section>
  </>;
}
async function Account() {
  const s = accountStyles;
  const [response,nationalResponse,linksResponse] = await Promise.all([customerApi("/api/v1/mobile/account"),customerApi("/api/v1/mobile/account/national-id"),customerApi("/api/v1/mobile/account/organization-links")]);
  if (response?.status===401) redirect("/login");
  const account=await response?.json().catch(()=>null);
  const profile=nationalResponse?.ok?parseCustomerNationalId(await nationalResponse.json().catch(()=>null)):null;
  const links=linksResponse?.ok?parseAccountLinks(await linksResponse.json().catch(()=>null)):null;
  if(!response?.ok||!account||(account.preferredName!==null&&typeof account.preferredName!=="string"))
    return <article className={s.card} role="status">{emptyMessage}</article>;
  const avatar=customerAvatarDataUrl(account.avatarDataUrl);
  return <div className={`${s.columns} ${s.liveColumns}`}>
    <div className={s.primaryColumn}>
      <section className={s.card}><div className={s.profileHeader}><span className={s.initialAvatar}>{avatar?<img src={avatar} alt="عکس پروفایل" className={s.liveAvatarPhoto}/>:<img src="/brand/dashboard-nav-user.svg" alt="" width={32} height={32}/>}</span><div className={s.profileName}><strong>{account.preferredName||"حساب کاربری چارخونه"}</strong></div></div>
        <AccountPhotoForm hasPhoto={avatar!==null}/><div className={s.divider}/>
        <AccountNameForm initialName={account.preferredName??""}/><div className={s.divider}/>
        <AccountNationalIdForm profile={profile}/>
      </section>
      {links!==null&&<AccountOrganizationLinks links={links}/>}
    </div>
    <aside className={s.secondaryColumn}><section className={s.settingsCard}><h2>راهنما</h2>
      <div className={s.settingsList}><a className={s.liveSettingsRow} href="/terms?from=account"><span>قوانین و مقررات</span><span aria-hidden="true">‹</span></a>
        <div className={s.divider}/><a className={s.liveSettingsRow} href="/privacy?from=account"><span>حریم خصوصی</span><span aria-hidden="true">‹</span></a></div>
    </section></aside>
  </div>;
}
export default async function CustomerPanelPage({ params, searchParams }: { params: Promise<{ section: string }>; searchParams: Promise<{ page?: string | string[]; plansPage?: string | string[]; contractId?: string | string[]; collectionMonth?:string|string[];collectionResult?:string|string[];boundContributionResult?:string|string[];confirmation?: string | string[]; role?: string | string[]; state?: string | string[] }> }) {
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true") notFound();
  const { section } = await params;
  const query = await searchParams;
  const rawPage = query.page;
  const rawPlansPage = query.plansPage;
  const plansPage = typeof rawPlansPage === "string" && /^[1-9]\d{0,4}$/.test(rawPlansPage) && Number(rawPlansPage) <= 10000 ? Number(rawPlansPage) : 1;
  const page = typeof rawPage === "string" && /^[1-9]\d{0,4}$/.test(rawPage) && Number(rawPage) <= 10000 ? Number(rawPage) : 1;
  if (section !== "contracts" && section !== "register" && section !== "plans" && section !== "membership" && section !== "credit-verification" && section !== "receive-pay" && section !== "account" && section !== "properties" && section !== "calculator") notFound();
  const dashboardResult = await readCustomerDashboard();
  const boundApplication=dashboardResult.registration?.application;
  const boundMembership=section==="membership"&&boundApplication?.status==="FundingPending"&&dashboardResult.dashboard?await readBoundMembershipReadiness(boundApplication.creditApplicationId):null;
  const boundContribution=section==="receive-pay"&&tenantBoundContributionEnabled()&&boundApplication&&dashboardResult.dashboard&&(query.contractId===undefined||isContractFundingId(query.contractId))?await readTenantBoundContribution(boundApplication.creditApplicationId,dashboardResult.dashboard,isContractFundingId(query.contractId)?query.contractId:undefined):null;
  if (dashboardResult.unauthorized) redirect("/user/home");
  if (dashboardResult.needsActivation) redirect("/user/home");
  if (section === "calculator") return <main className={calculatorStyles.page}><section className={calculatorStyles.mainContent}>
    <PanelHeader title="ماشین‌حساب" description="برآورد رهن کامل براساس تنظیمات جاری چارخونه"/>
    {dashboardResult.dashboard ? <><LiveFinancingEstimate/><div className={ui.actions}><a className={ui.primary} href="/user/contracts/register/plans">مشاهده طرح‌های تأمین مالی</a><a className={ui.secondary} href="/user/home">بازگشت به خانه</a></div></> : <p role="status">{emptyMessage}</p>}
  </section><UserPanelSidebar live section="home" /></main>;
  if (section === "properties") return <main className={propertyStyles.page}><section className={propertyStyles.mainContent}>
    <PanelHeader title="املاک من" description="املاک مرتبط با قراردادهای شما" action={{label:"ثبت قرارداد",href:"/user/contracts/register"}}/>
    {dashboardResult.dashboard ? <LiveProperties page={page}/> : <p role="status">{emptyMessage}</p>}
  </section><UserPanelSidebar live section="home" /></main>;
  const trackingResult = section === "register" ? await readCustomerContractRegistration() : null;
  const intakeResult=section==="register"?await readCustomerIntake():null;
  const bankSummary=section==="register"&&dashboardResult.registration?.application?.status==="DecisionReady"?await readIntakeBankSummary(dashboardResult.registration.application.creditApplicationId):null;
  if (trackingResult?.unauthorized) redirect("/login");
  const s = section === "contracts" || section === "register" || section === "plans" || section === "membership" || section === "credit-verification" ? contractStyles : section === "receive-pay" ? paymentStyles : accountStyles;
  const title = section === "membership" ? "عضویت چارخونه" : section === "credit-verification" ? "اعتبارسنجی" : section === "plans" ? "طرح‌های تأمین مالی" : section === "register" ? "ثبت قرارداد" : section === "contracts" ? "قراردادها" : section === "receive-pay" ? "دریافت و پرداخت" : "حساب من";
  return <main className={s.page}><section className={s.mainContent}>
    <PanelHeader title={title} description={section==="contracts"?"مدیریت قراردادهای مالک و مستأجر":section==="receive-pay"?"پیگیری تعهدات و سوابق مالی قراردادها":section==="account"?"مشخصات حساب شما":section==="register"?"بررسی فایل اصلی خودنویس و پیگیری درخواست":section==="plans"?"طرح‌های منتشرشده تأمین مالی بانک‌ها":section==="membership"?"طرح‌ها و سابقه عضویت": "پیگیری اعتبارسنجی پرونده"} action={section==="contracts"?{label:"ثبت قرارداد",href:"/user/contracts/register"}:undefined}/>
    {section === "membership" ? (dashboardResult.dashboard ? <LiveMembership purchasePage={page} plansPage={plansPage} funding={boundMembership??dashboardResult.approvedFunding} bound={!!boundMembership} /> : <p role="status">{emptyMessage}</p>) : section === "credit-verification" ? (dashboardResult.dashboard ? <LiveCreditVerification application={dashboardResult.registration?.application ?? null} /> : <p role="status">{emptyMessage}</p>) : section === "plans" ? (dashboardResult.dashboard ? <LiveLoanPlans registration={dashboardResult.registration} selectedPlan={dashboardResult.selectedPlan} /> : <p role="status">{emptyMessage}</p>) : section === "register" ? (dashboardResult.dashboard ? <LiveRegisterContract registration={dashboardResult.registration} tracking={trackingResult?.tracking ?? null} intake={intakeResult?.intake??null} intakeAvailable={intakeResult?.available===true} bankSummary={bankSummary} /> : <p role="status">{emptyMessage}</p>) : section === "account" ? <Account /> : section === "receive-pay" ? (query.contractId !== undefined && !isContractFundingId(query.contractId) ? <p role="status">قرارداد انتخاب‌شده معتبر نیست. لطفاً از فهرست قراردادها انتخاب کنید.</p> : <>{boundContribution&&boundApplication&&<BoundContributionCard entry={boundContribution} applicationId={boundApplication.creditApplicationId} placement={false} requestPath="/user/receive-pay/bound-contribution-request" canSubmit={!!boundContributionOrigin()} result={query.boundContributionResult}/>} {isContractFundingId(query.contractId) && <>{dashboardResult.dashboard&&<CustomerStructuredCollectionCard contractId={query.contractId} query={query}/>}<ContractFundingCard contractId={query.contractId} /><CustomerSettlementCard contractId={query.contractId}/><CustomerLifecycleCard contractId={query.contractId}/><CustomerMonthlyProgressCard contractId={query.contractId}/></>}<PayList page={page} contractId={isContractFundingId(query.contractId)?query.contractId:undefined} contribution={dashboardResult.contribution} /></>) : dashboardResult.dashboard ?
      query.confirmation !== undefined && !confirmationId(query.confirmation) ?
      <p role="status">قرارداد انتخاب‌شده برای تأیید نهایی معتبر نیست.</p> :
      <>{confirmationId(query.confirmation) && <FinalConfirmationCard contractId={query.confirmation}/>}<ContractList dashboard={dashboardResult.dashboard} roleFilter={query.role} statusFilter={query.state} /></> :
      <p role="status">{emptyMessage}</p>}
  </section><UserPanelSidebar live section={section === "receive-pay" ? "payments" : section === "register" || section === "plans" || section === "membership" || section === "credit-verification" ? "contracts" : section} /></main>;
}
