import { faCount, faDate, toman } from "@/lib/customerPanelData";
import type { CustomerDashboard, FinancialActivityPage, RegistrationApplication } from "@/lib/customerPanelData";
import type { MembershipPurchasesPage } from "@/lib/membershipData";
import { customerHomeSummary } from "@/lib/customerHomeModel";
import { contractLifecycleLabel } from "@/lib/contractFundingData";
import styles from "./page.module.css";

const access=[
  {label:"ثبت قرارداد خودنویس",href:"/user/contracts/register",icon:"/brand/dashboard-quick-file.svg"},
  {label:"قراردادهای من",href:"/user/contracts",icon:"/brand/dashboard-nav-file.svg"},
  {label:"ماشین‌حساب",href:"/user/calculator",icon:"/brand/dashboard-calculator.svg"},
  {label:"املاک من",href:"/user/properties",icon:"/brand/dashboard-quick-home.svg"},
  {label:"طرح‌های تأمین مالی",href:"/user/contracts/register/plans",icon:"/brand/dashboard-quick-file.svg"},
  {label:"طرح‌های عضویت",href:"/user/contracts/register/plans/membership",icon:"/brand/dashboard-nav-card.svg"},
  {label:"دریافت و پرداخت",href:"/user/receive-pay",icon:"/brand/dashboard-nav-card.svg"},
  {label:"حساب من",href:"/user/account",icon:"/brand/dashboard-nav-user.svg"},
];
const paymentStatus:Record<string,string>={Created:"ایجادشده",Pending:"در انتظار",Succeeded:"موفق",Failed:"ناموفق",Unknown:"نامشخص",
 ReconciliationRequired:"نیازمند تطبیق مالی",ArrearsBlocked:"مسدود به علت معوقه",Reversed:"برگشت‌خورده"};
const applicationStatus:Record<string,string>={Draft:"پیش‌نویس",IdentityPending:"در انتظار احراز هویت",OrganizationCheckPending:"در انتظار بررسی سازمان",
 PlanSelectionPending:"در انتظار انتخاب طرح",PropertyContractPending:"در انتظار استعلام قرارداد",ExternalChecksPending:"در انتظار بررسی تکمیلی",
 ExternalCheckIndeterminate:"نتیجه بررسی نامشخص",NeedsDocuments:"نیازمند مدارک",DecisionReady:"آماده بررسی تصمیم",
 BankApprovalPending:"در انتظار تأیید بانک",FundingPending:"در انتظار تأمین مالی",ApprovedFunded:"تأمین مالی شده",Rejected:"رد شده",Withdrawn:"انصراف داده شده",Expired:"منقضی شده"};
const count=(v:number|null)=>v===null?"در دسترس نیست":faCount(v);
function Badge({children,tone="green"}:{children:React.ReactNode;tone?:"green"|"orange"|"blue"|"red"|"gray"}){
 return <span className={`${styles.badge} ${styles[`badge_${tone}`]}`}>{children}</span>;
}
export function CustomerHomeContent({dashboard,financial,membership,registration}:{dashboard:CustomerDashboard;
 financial:FinancialActivityPage|null;membership:MembershipPurchasesPage|null;registration:{application:RegistrationApplication|null}|null}){
 const application=registration?.application??null;
 const model=customerHomeSummary(dashboard,financial,membership,application);
 const membershipItem=model.activeMemberships?.[0];
 return <>
  <section className={styles.overviewGrid} data-node-id="144:162" aria-label="خلاصه حساب">
    <article className={styles.overviewCard}><p className={styles.cardLabel}>قراردادهای فعال</p><strong className={styles.primaryValue}>{faCount(model.activeContracts)}</strong>
      <p className={styles.cardHint}>{faCount(model.activeTenant)} مستأجر، {faCount(model.activeOwner)} مالک · از قراردادهای اخیر</p>
      <a className={styles.liveCardLink} href="/user/contracts">مشاهده قراردادها</a></article>
    <article className={styles.overviewCard}><div className={styles.cardTopRow}><Badge tone="orange">پرداخت</Badge><p className={styles.cardLabel}>پرداخت‌های در جریان</p></div>
      <strong className={styles.accentValue}>{count(model.tenantPending?.length??null)}</strong><p className={styles.cardHint}>از سوابق مالی اخیر مستأجر</p><a className={styles.liveCardLink} href="/user/receive-pay">مشاهده وضعیت مالی</a></article>
    <article className={styles.overviewCard}><div className={styles.cardTopRow}><Badge>دریافت</Badge><p className={styles.cardLabel}>دریافت‌های در جریان</p></div>
      <strong className={styles.primaryValue}>{count(model.ownerPending?.length??null)}</strong><p className={styles.cardHint}>از سوابق مالی اخیر مالک</p><a className={styles.liveCardLink} href="/user/receive-pay">مشاهده دریافتی‌ها</a></article>
    <article className={styles.overviewCard}><p className={styles.cardLabel}>پرونده تأمین مالی</p><strong className={styles.primaryValue}>{registration===null?"در دسترس نیست":application?applicationStatus[application.status]??"وضعیت ثبت‌شده":"بدون پرونده"}</strong>
      <a className={styles.liveCardLink} href="/user/contracts/register">پیگیری پرونده</a></article>
  </section>
  <section className={styles.liveQuickSection} aria-labelledby="live-quick-title">
    <h2 id="live-quick-title">دسترسی سریع</h2>
    <nav className={styles.liveQuickGrid} aria-label="دسترسی سریع حساب">
      {access.map(x=><a key={x.href} href={x.href} className={styles.liveQuickItem}><span className={styles.quickIcon}><img src={x.icon} alt="" width={20} height={20}/></span><span className={styles.liveQuickLabel}>{x.label}</span><span className={styles.chevron} aria-hidden="true">‹</span></a>)}
    </nav>
  </section>
  <section className={styles.actionsSection} data-node-id="144:186">
    <h2>اقدام‌های موردنیاز</h2>
    <article className={styles.actionCard}><a className={styles.actionButton} href="/user/contracts/register">{application?"ادامه و پیگیری":"ثبت قرارداد"}</a>
      <div className={styles.actionContent}><div className={styles.actionTitleRow}><Badge tone="orange">{application?"پرونده":"شروع"}</Badge><strong>{application?"پیگیری درخواست تأمین مالی":"ثبت قرارداد مالک یا مستأجر"}</strong></div>
      <p>{application?"وضعیت درخواست و مراحل در دسترس را بررسی کنید.":"PDF اصلی قرارداد خودنویس را بخوانید؛ ثبت قطعی تنها پس از استعلام معتبر انجام می‌شود."}</p></div></article>
    <article className={styles.actionCard}><a className={styles.actionButton} href="/user/contracts/register/plans">مشاهده طرح‌ها</a>
      <div className={styles.actionContent}><div className={styles.actionTitleRow}><Badge tone="blue">تأمین مالی</Badge><strong>طرح‌های بانکی و شرایط تأمین مالی</strong></div><p>طرح‌های منتشرشده را بررسی کنید؛ انتخاب طرح وابسته به مرحله پرونده و احراز شرایط است.</p></div></article>
  </section>
  <section className={styles.membershipCard} data-node-id="184:413">
    <div className={styles.membershipTitle}><Badge>عضویت</Badge><strong>عضویت چارخونه</strong></div>
    <div className={styles.membershipInfo}>
      {!membership?<span>سوابق عضویت در دسترس نیست.</span>:membershipItem?<><div className={styles.infoPair}><strong>{membershipItem.name}</strong></div><div className={styles.infoPair}><span>باقی‌مانده</span><strong>{faCount(membershipItem.remainingUses)} بار</strong></div><div className={styles.infoPair}><span>سقف</span><strong>{toman(membershipItem.capRial)}</strong></div></>:<span>عضویت فعال در سوابق اخیر ثبت نشده است.</span>}
      <a className={styles.liveCardLink} href="/user/contracts/register/plans/membership">مشاهده عضویت‌ها</a>
    </div>
  </section>
  <section className={styles.recentBlock} aria-label="قراردادهای اخیر" data-node-id="144:201">
    <div className={styles.sectionHeader}><a className={styles.liveCardLink} href="/user/contracts">مشاهده همه قراردادها</a><h2>قراردادهای اخیر</h2></div>
      <div className={styles.contractList}>
       {dashboard.contracts.length===0?<article className={styles.contractCard}><p>هنوز قراردادی در این حساب ثبت نشده است.</p><a className={styles.actionButton} href="/user/contracts/register">ثبت قرارداد</a></article>:dashboard.contracts.slice(0,3).map(c=><article key={c.contractId} className={styles.contractCard}>
        <div className={styles.contractHeader}><div className={styles.badgeRow}><Badge tone={c.role==="Tenant"?"blue":"green"}>{c.role==="Tenant"?"مستأجر":"مالک"}</Badge><Badge tone={c.status==="Active"?"green":"gray"}>{contractLifecycleLabel(c.status)}</Badge></div><strong>قرارداد <bdi>{c.contractId.slice(0,8)}</bdi></strong></div>
        <div className={styles.divider}/><div className={styles.contractMeta}><strong>اجاره ماهانه: {toman(c.monthlyRentRial)}</strong><span>به‌روزرسانی: {faDate(c.updatedAtUtc)}</span></div>
        <a className={styles.liveCardLink} href={`/user/receive-pay?contractId=${encodeURIComponent(c.contractId)}`}>جزئیات مالی قرارداد</a>
       </article>)}</div>
  </section>
  <section className={styles.financialSection} data-node-id="144:252">
    <div className={styles.sectionHeader}><a className={styles.liveCardLink} href="/user/receive-pay">مشاهده همه</a><h2>دریافت و پرداخت</h2></div>
    {!financial?<article className={styles.contractCard} role="status">سوابق مالی در حال حاضر در دسترس نیست.</article>:financial.items.length===0?<article className={styles.contractCard}>هنوز دریافت یا پرداختی برای این حساب ثبت نشده است.</article>:
      <div className={styles.activityTable}><div className={styles.tableHeader}><span>وضعیت</span><span>تاریخ</span><span>مبلغ</span><span>قرارداد</span><span>نوع</span></div>
      {financial.items.slice(0,5).map(x=><div key={x.paymentInstructionId+":"+x.kind} className={styles.tableRow}><span><Badge tone={x.requiresReconciliation?"orange":"gray"}>{x.requiresReconciliation?"نیازمند تطبیق":paymentStatus[x.status]??"وضعیت ثبت‌شده"}</Badge></span><span className={styles.muted}>{faDate(x.dueAtUtc)}</span><strong>{toman(x.amountRial)}</strong><span><a className={styles.liveCardLink} href={`/user/receive-pay?contractId=${encodeURIComponent(x.contractId)}`}><bdi>{x.contractId.slice(0,8)}</bdi></a></span><span><Badge tone={x.role==="Tenant"?"red":"green"}>{x.role==="Tenant"?"پرداخت":"دریافت"}</Badge></span></div>)}</div>}
  </section>
 </>;
}
