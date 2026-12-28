import { redirect } from "next/navigation";
import { readMembershipPlans, readMembershipPurchases } from "@/lib/customerPanelApi";
import { faCount, faDate, toman } from "@/lib/customerPanelData";
import { canUseBoundMembership, canUseMembership, type MembershipPlan, type MembershipPurchase } from "@/lib/membershipData";
import { MembershipPrepareForm } from "./MembershipPrepareForm";
import { MembershipUseForm } from "./MembershipUseForm";
import styles from "@/app/user/contracts/page.module.css";
import ui from "./LivePanel.module.css";

const url = (p: number, pl: number) => `/user/contracts/register/plans/membership?page=${p}&plansPage=${pl}`;
const statusText = { Active: "عضویت فعال؛ پرداخت تأیید شده", AwaitingPayment: "در انتظار تأیید پرداخت", Refunded: "وجه برگشت داده شده", RequiresActivation: "نیازمند فعال‌سازی" };
function Details({ item }: { item: Pick<MembershipPlan, "uses" | "capRial" | "feeRial"> }) {
  return <><p>تعداد دفعات استفاده: {faCount(item.uses)}</p>
    <p>سقف تأمین مالی هر استفاده: {toman(item.capRial)}</p>
    <p>حق عضویت: {toman(item.feeRial)}</p></>;
}
function Paginator({ page, hasMore, other, kind }: { page: number; hasMore: boolean; other: number; kind: "plans" | "purchases" }) {
  const link = (n: number) => kind === "plans" ? url(other, n) : url(n, other);
  if(page===1&&!hasMore)return null;
  return <nav className={ui.pagination} aria-label={kind === "plans" ? "صفحات طرح‌ها" : "صفحات سوابق عضویت"}>
    {page > 1 && <a href={link(page - 1)}>صفحه قبل</a>}<span>صفحه {faCount(page)}</span>
    {hasMore && page < 10000 && <a href={link(page + 1)}>صفحه بعد</a>}
  </nav>;
}

export async function LiveMembership({ purchasePage, plansPage, funding, bound=false }: {
  purchasePage: number; plansPage: number; bound?:boolean; funding: { applicationId: string; approvedLoanRial: string } | null;
}) {
  const [purchases, plans] = await Promise.all([readMembershipPurchases(purchasePage), readMembershipPlans(plansPage)]);
  if (purchases.unauthorized || plans.unauthorized) redirect("/login");
  const history = purchases.data, catalog = plans.data;
  return <>
    <div className={ui.actions}><a className={ui.secondary} href="/user/contracts/register">بازگشت به ثبت قرارداد</a><a className={ui.secondary} href="/user/contracts/register/plans">طرح‌های تأمین مالی</a></div>
    <section className={styles.contractList}>
      <h2 className={ui.title}>عضویت‌های من</h2>{bound&&<p><a className={ui.secondary} href="/user/receive-pay">مشاهده وضعیت پرداخت آورده</a></p>}
      {!history ? <p role="status">سوابق عضویت در دسترس نیست.</p> : <>
        {history.items.length === 0 && <article className={ui.empty}><img src="/brand/dashboard-nav-card.svg" alt=""/><div className={ui.emptyBody}><strong>سابقه خرید عضویتی ثبت نشده است.</strong><p>پس از خرید و تأیید پرداخت، اطلاعات عضویت در اینجا نمایش داده می‌شود.</p></div></article>}
        {history.items.map((item: MembershipPurchase) => <article key={item.id} className={styles.contractCard}>
          <h3>{item.name}</h3>
          <strong>{statusText[item.status]}</strong>
          <Details item={item} />
          <p>دفعات مصرف‌شده: {faCount(item.usedCount)} · باقی‌مانده: {faCount(item.remainingUses)}</p>
          <p>تاریخ ثبت خرید: {faDate(item.capturedAtUtc)}</p>
          {item.paidAtUtc && <p>تاریخ ثبت پرداخت: {faDate(item.paidAtUtc)}</p>}
          {funding && (bound?canUseBoundMembership(item,history.usageEnabled,funding.approvedLoanRial):canUseMembership(item, history.usageEnabled, "ApprovedFunded", funding.approvedLoanRial)) &&
            <MembershipUseForm key={item.id + ":" + funding.applicationId + ":" + item.usedCount} purchaseId={item.id}
              applicationId={funding.applicationId} purchasePage={purchasePage} approvedLoanRial={funding.approvedLoanRial} />}
        </article>)}
        <Paginator page={purchasePage} hasMore={history.hasMore} other={plansPage} kind="purchases" />
      </>}
    </section>
    <section className={styles.contractList}>
      <h2 className={ui.title}>طرح‌های عضویت منتشرشده</h2>
      {!catalog ? <p role="status">طرح‌های عضویت در دسترس نیستند.</p> : <>
        {catalog.items.length === 0 && <article className={ui.empty}><div className={ui.emptyBody}><strong>طرح منتشرشده‌ای وجود ندارد.</strong><p>طرح‌های مصوب پس از انتشار نمایش داده می‌شوند.</p></div></article>}
        {catalog.items.map(item => <article key={item.id} className={styles.contractCard}>
          <h3>{item.name}</h3><Details item={item} />
          {funding&&<MembershipPrepareForm applicationId={funding.applicationId} planId={item.id} revision={item.revision}/>}
        </article>)}
        <Paginator page={plansPage} hasMore={catalog.hasMore} other={purchasePage} kind="plans" />
      </>}
      <p className={ui.notice}>پرداخت آنلاین هنوز در دسترس نیست؛ عضویت پس از تأیید پرداخت فعال می‌شود.</p>
    </section>
  </>;
}
