import { adminUserDigits } from "@/lib/adminUserDisplay";
import Link from "next/link";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { getPilotPayments, isAdminPreviewMode } from "@/lib/pilotOperations";
import { listManualEvidence } from "@/lib/adminManualPayment";
import { formatPaymentKind, formatPaymentStatus } from "@/lib/adminPaymentLabels";
import { dashboardRial } from "@/lib/adminDashboardValues";
import PaymentSectionNav from "../PaymentSectionNav";

type Query=Record<string,string|string[]|undefined>;
const first=(v:Query[string])=>Array.isArray(v)?v[0]:v;
const statuses=["ReconciliationRequired","Unknown","Pending"] as const;
const safePage=(value:Query[string])=>{const n=Number(first(value)??"1");return Number.isSafeInteger(n)&&n>=1&&n<=10000?n:1;};
const date=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(value));
const typeLabels:Record<string,string>={tenant:"پرداخت مستأجر",owner:"تسویه مالک",partner:"تسویه شریک"};

export default async function AdminReconciliationPage({searchParams}:{searchParams:Promise<Query>}) {
  if ((await readAdminPanelAccess()).mode!=="admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const query=await searchParams;
  const status=statuses.find(x=>x===first(query.status))??"ReconciliationRequired";
  const page=safePage(query.page),manualPage=safePage(query.manualPage);
  const [queue,manual]=await Promise.all([
    isAdminPreviewMode()?Promise.resolve(undefined):getPilotPayments(page,50,status).catch(()=>undefined),
    listManualEvidence(manualPage).catch(()=>undefined),
  ]);
  const href=(p:number,m:number,s:string=status)=>`/admin/payments/reconciliation?status=${s}&page=${p}&manualPage=${m}`;
  return <section className="admin-payments" data-name="Admin / Payments / Reconciliation">
    <header className="admin-payments__header"><div className="admin-payments__heading"><h1>کارتابل بررسی مغایرت‌ها</h1><p>پیگیری وضعیت دستورهای پرداخت و مستندات ثبت‌شده، بدون تأیید یا تغییر مانده مالی</p></div></header>
    <PaymentSectionNav active="reconciliation"/>
    <section className="admin-payments__controls"><nav className="admin-payments__filters" aria-label="وضعیت پیگیری پرداخت">
      {statuses.map(key=><Link key={key} aria-current={status===key?"page":undefined} className={`admin-payments__filter admin-payments__filter--${status===key?"active":"neutral"}`} href={href(1,manualPage,key)}>{formatPaymentStatus(key)}</Link>)}
    </nav><p className="admin-payments__source-note">مبلغ‌ها، مبالغ دستور پرداخت هستند؛ نه مبلغ اختلاف محاسبه‌شده.</p></section>
    <section className="admin-payments__table-card"><h2 className="admin-payments__queue-heading">دستورهای پرداخت نیازمند پیگیری</h2>
      {!queue?<p role="alert" className="admin-payments__queue-heading">صف پرداخت‌ها در دسترس نیست.</p>:<>
      <div className="admin-payments__table-wrap"><table className="admin-payments__real-table"><thead><tr><th>دستور پرداخت</th><th>مبلغ دستور</th><th>وضعیت فعلی</th><th>نتیجه بیرونی / مرجع</th><th>آخرین به‌روزرسانی</th><th>پیگیری</th></tr></thead><tbody>
        {queue.items.map(item=><tr key={item.paymentInstructionId}><td><strong>دستور پرداخت</strong><small>{formatPaymentKind(item.kind)}</small></td><td>{dashboardRial(item.amountRial)}</td><td>{formatPaymentStatus(item.paymentStatus)}</td><td>{item.externalTransactionStatus?formatPaymentStatus(item.externalTransactionStatus):"ثبت نشده"}<small><bdi>{item.externalReference??item.reasonCode??"بدون مرجع"}</bdi></small></td><td>{date(item.updatedAtUtc)}</td><td><Link className="admin-payments__payment-link" href={`/admin/payments/${item.paymentInstructionId}`}>مشاهده جزئیات</Link></td></tr>)}
        {queue.items.length===0?<tr><td colSpan={6} className="admin-payments__real-empty">۰ پرداخت در وضعیت انتخاب‌شده</td></tr>:null}</tbody></table></div>
        <footer className="admin-payments__footer"><nav className="admin-payments__pagination">
          {page>1?<Link href={href(page-1,manualPage)}>قبلی</Link>:<span>قبلی</span>}<strong>{page.toLocaleString("fa-IR")}</strong>{queue.hasMore&&page<10000?<Link href={href(page+1,manualPage)}>بعدی</Link>:<span>بعدی</span>}
        </nav><p>{queue.items.length.toLocaleString("fa-IR")} پرداخت در این صفحه</p></footer>
      </>}
    </section>
    <section className="admin-payments__table-card" id="manual-evidence"><h2 className="admin-payments__queue-heading">مستندات پرداخت دستی در انتظار بررسی</h2>
      <p className="admin-payments__queue-heading">ثبت رسید به معنی تأیید پرداخت نیست. نتیجه تطبیق باید از مسیر مصوب مالی به دست آید.</p>
      {!manual?<p role="alert" className="admin-payments__queue-heading">مستندات دستی در دسترس نیست یا قابلیت ثبت مستند فعال نشده است.</p>:<>
        <div className="admin-payments__table-wrap"><table className="admin-payments__real-table"><thead><tr><th>نوع / مقصد</th><th>مبلغ رسید</th><th>بانک و مرجع</th><th>تاریخ پرداخت</th><th>وضعیت مستند</th><th>عملیات</th></tr></thead><tbody>
          {manual.items.map(item=><tr key={item.id}><td>{typeLabels[item.paymentType]??item.paymentType}<small>مقصد ثبت‌شده</small>{item.targetKind==="case"?<Link className="admin-payments__payment-link" href={`/admin/cases/${item.targetId}`}>مشاهده پرونده</Link>:null}</td><td>{dashboardRial(item.amountRial)}</td><td>{item.issuerName}<small><bdi>{adminUserDigits(item.bankReference)}</bdi></small></td><td>{date(item.paidAtUtc)}</td><td>{item.status==="PendingReconciliation"?"در انتظار تطبیق و تأیید مالی":item.status}<small>{item.reason}</small></td><td><a className="admin-payments__payment-link" href={`/admin/api/pilot/manual-payments/${item.id}/receipt`}>دریافت مستند</a></td></tr>)}
          {manual.items.length===0?<tr><td colSpan={6} className="admin-payments__real-empty">۰ مستند در این صفحه</td></tr>:null}</tbody></table></div>
          <footer className="admin-payments__footer"><nav className="admin-payments__pagination">
            {manualPage>1?<Link href={href(page,manualPage-1)+"#manual-evidence"}>قبلی</Link>:<span>قبلی</span>}<strong>{manualPage.toLocaleString("fa-IR")}</strong>{manual.hasMore&&manualPage<10000?<Link href={href(page,manualPage+1)+"#manual-evidence"}>بعدی</Link>:<span>بعدی</span>}
          </nav><p>{manual.items.length.toLocaleString("fa-IR")} مستند در این صفحه</p></footer>
      </>}
    </section>
  </section>;
}
