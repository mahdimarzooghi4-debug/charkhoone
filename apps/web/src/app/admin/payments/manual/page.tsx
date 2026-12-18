import Link from "next/link";
import { randomUUID } from "node:crypto";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { listManualEvidence, type ManualEvidencePage } from "@/lib/adminManualPayment";
import { dashboardRial } from "@/lib/adminDashboardValues";
import { getPilotCases } from "@/lib/pilotOperations";
import { isPartnerKind, listPartners, formatPartnerCode, type PartnerKind } from "@/lib/adminPartnerDirectory";
import { formatCaseStatus } from "@/lib/adminCaseLabels";

type Query = Record<string,string|string[]|undefined>;
const first = (v:Query[string]) => Array.isArray(v)?v[0]:v;
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const typeLabels: Record<string,string> = {tenant:"پرداخت مستأجر",owner:"تسویه مالک",partner:"تسویه شریک"};
type TargetKind = "case" | PartnerKind;
type Choices = { items: { id: string; label: string }[]; hasMore: boolean };
const targetLabels: Record<TargetKind,string> = {case:"پرونده",banks:"بانک",organizations:"سازمان",brokerages:"کارگزاری"};
const safePage = (value: string | undefined) => {
  const page = Number(value ?? "1");
  return Number.isSafeInteger(page) && page >= 1 && page <= 10000 ? page : 1;
};
async function choices(kind: TargetKind, page: number): Promise<Choices | null> {
  try {
    if (kind === "case") {
      const result = await getPilotCases(page, 25);
      return {items:result.items.map(row=>({id:row.creditApplicationId,label:row.creditApplicationId+" — "+formatCaseStatus(row.applicationStatus)})),hasMore:result.hasMore===true};
    }
    const result = await listPartners(kind,page);
    return {items:result.items.map(row=>({id:row.id,label:row.name+" — "+formatPartnerCode(row.partnerCode,kind)})),hasMore:result.hasMore===true};
  } catch { return null; }
}
const formatDate = (time:string) => new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(time));

export default async function AdminManualPaymentPage({searchParams}:{searchParams:Promise<Query>}) {
  const access = await readAdminPanelAccess();
  if (access.mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const query = await searchParams;
  const rawPage = Number(first(query.page) ?? "1");
  const page = Number.isSafeInteger(rawPage) && rawPage >= 1 && rawPage <= 10000 ? rawPage : 1;
  let result: ManualEvidencePage | undefined;
  try { result = await listManualEvidence(page); } catch { /* fail closed */ }
  const retry = first(query.requestId);
  const requestId = retry && guid.test(retry) ? retry : randomUUID();
  const origin = process.env.CHARKHOONE_ADMIN_MANUAL_PAYMENT_ORIGIN;
  let canSubmit = false;
  try { const u = new URL(origin ?? ""); canSubmit = !!result && u.protocol === "https:" && u.origin === origin; } catch { /* Not configured */ }
  const rawKind = first(query.targetKind);
  const targetKind: TargetKind = isPartnerKind(rawKind) ? rawKind : "case";
  const targetPage = safePage(first(query.targetPage));
  const bankPage = safePage(first(query.bankPage));
  const [targets, banks] = canSubmit ? await Promise.all([choices(targetKind,targetPage),choices("banks",bankPage)]) : [null,null];
  const selectionUrl = (nextTargetPage:number,nextBankPage:number) => "/admin/payments/manual?" + new URLSearchParams({requestId,targetKind,targetPage:String(nextTargetPage),bankPage:String(nextBankPage),page:String(page)}).toString();
  const hasSelection = !!targets?.items.length && !!banks?.items.length;
  return (
    <section className="admin-manual-payment" data-node-id="730:12" data-name="Admin / Manual Payment">
      <header className="admin-manual-payment__header">
        <Link className="admin-manual-payment__back" href="/admin/payments">بازگشت به پرداخت‌ها</Link>
        <div><h1>ثبت پرداخت دستی</h1><p>ثبت مستند پرداخت خارج از مسیر خودکار، بدون تغییر وضعیت یا مانده مالی</p></div>
      </header>
      {first(query.result) === "recorded" && result?.items.some(row=>row.id === first(query.recordedId)) ? <p role="status">مستند ثبت شد؛ در انتظار تطبیق و تأیید مالی است.</p> : null}
      {first(query.result) === "error" ? <p role="alert">ثبت تأیید نشد. شناسه‌ها و شماره مرجع را بررسی کنید؛ برای تلاش مجدد همان شناسه درخواست حفظ شده است.</p> : null}
      {!canSubmit ? <section className="admin-manual-payment__card" role="status">مسیر ثبت مستند یا ارتباط امن هنوز فعال یا در دسترس نیست. <Link href="/admin/payments">مشاهده تراکنش‌ها</Link></section> : <>
        <section className="admin-manual-payment__card"><h2>انتخاب نوع مقصد و فهرست‌ها</h2>
          <form method="get" action="/admin/payments/manual"><input type="hidden" name="requestId" value={requestId}/><input type="hidden" name="page" value={page}/><label><span>نوع مقصد</span><select name="targetKind" defaultValue={targetKind}>{Object.entries(targetLabels).map(([kind,label])=><option key={kind} value={kind}>{label}</option>)}</select></label> <button type="submit" className="admin-manual-payment__submit">نمایش مقصدها</button></form>
          <p>ابتدا مقصد و صفحه فهرست را انتخاب کنید؛ تغییر صفحه قبل از تکمیل مستند انجام شود.</p>
          <nav aria-label="صفحات مقصد">{targetPage>1?<Link href={selectionUrl(targetPage-1,bankPage)}>مقصدهای قبلی</Link>:null} <span>صفحه مقصد {targetPage.toLocaleString("fa-IR")}</span> {targets?.hasMore&&targetPage<10000?<Link href={selectionUrl(targetPage+1,bankPage)}>مقصدهای بعدی</Link>:null}</nav>
          <nav aria-label="صفحات بانک صادرکننده">{bankPage>1?<Link href={selectionUrl(targetPage,bankPage-1)}>بانک‌های قبلی</Link>:null} <span>صفحه بانک {bankPage.toLocaleString("fa-IR")}</span> {banks?.hasMore&&bankPage<10000?<Link href={selectionUrl(targetPage,bankPage+1)}>بانک‌های بعدی</Link>:null}</nav>
          {!targets||!banks?<p role="alert">فهرست مقصد یا بانک در دسترس نیست؛ ثبت مستند تا دریافت فهرست ممکن نیست.</p>:!hasSelection?<p role="status">برای ثبت مستند، مقصد و بانک صادرکننده رسید باید قبلاً در سامانه ثبت شده باشند.</p>:null}
        </section>
        {hasSelection&&<form className="admin-manual-payment__card" action="/admin/api/pilot/manual-payments" method="post" encType="multipart/form-data">
          <div className="admin-manual-payment__intro"><h2>اطلاعات و مستند پرداخت</h2><p>ثبت اطلاعات به معنای تأیید پرداخت نیست.</p></div>
          <input type="hidden" name="id" value={requestId}/>
          <div className="admin-manual-payment__grid">
            {targetKind==="case"?<label><span>نوع پرداخت</span><select name="paymentType" required defaultValue="tenant"><option value="tenant">پرداخت مستأجر</option><option value="owner">تسویه مالک</option></select></label>:<input type="hidden" name="paymentType" value="partner"/>}
            <input type="hidden" name="targetKind" value={targetKind}/>
            <label><span>مقصد ({targetLabels[targetKind]})</span><select name="targetId" required defaultValue=""><option value="" disabled>انتخاب مقصد واقعی</option>{targets?.items.map(row=><option key={row.id} value={row.id}>{row.label}</option>)}</select></label>
            <label><span>بانک صادرکننده رسید</span><select name="issuerBankId" required defaultValue=""><option value="" disabled>انتخاب بانک ثبت‌شده</option>{banks?.items.map(row=><option key={row.id} value={row.id}>{row.label}</option>)}</select></label>
            <label><span>تاریخ و زمان پرداخت (به وقت تهران)</span><input name="paidAtLocal" type="datetime-local" required/></label>
            <label><span>مبلغ به ریال</span><input name="amountRial" dir="ltr" inputMode="decimal" required maxLength={25} placeholder="مبلغ دقیق رسید"/></label>
            <label><span>شماره مرجع بانکی</span><input name="bankReference" dir="ltr" required maxLength={120}/></label>
            <label><span>روش پرداخت</span><select name="method" required defaultValue="transfer"><option value="transfer">واریز بانکی</option><option value="paya">پایا</option><option value="satna">ساتنا</option><option value="cash">نقدی (با سند بانکی)</option></select></label>
            <label><span>رسید بانکی (PDF، PNG یا JPG؛ تا ۲ مگابایت)</span><input name="receipt" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" required/></label>
            <label><span>وضعیت اولیه</span><input readOnly value="در انتظار تطبیق و تأیید مالی"/></label>
          </div>
          <label className="admin-manual-payment__notes"><span>دلیل ثبت دستی</span><textarea name="reason" required maxLength={1000}/></label>
          <div className="admin-manual-payment__footer"><p>مبلغ و رسید فقط برای بررسی مالی ثبت می‌شوند؛ هیچ تراکنش موفق یا تغییر مانده‌ای ایجاد نمی‌شود.</p><div>
            <Link href="/admin/payments">انصراف</Link><button className="admin-manual-payment__submit" type="submit">ثبت مستند</button></div></div>
        </form>}</>}
      {result ? <section className="admin-manual-payment__card">
        <h2>مستندات ثبت‌شده در انتظار تطبیق</h2>
        {result.items.length ? <div className="admin-dashboard__table-wrap"><table className="admin-dashboard__activity-table"><thead><tr>{["شناسه ثبت","نوع","مبلغ","بانک و مرجع","تاریخ پرداخت","مقصد و دلیل","وضعیت","رسید"].map(v=><th key={v}>{v}</th>)}</tr></thead>
          <tbody>{result.items.map(row=><tr key={row.id}><td dir="ltr">{row.id}</td><td>{typeLabels[row.paymentType] ?? row.paymentType}</td><td>{dashboardRial(row.amountRial)}</td><td>{row.issuerName} · <bdi>{row.bankReference}</bdi></td><td>{formatDate(row.paidAtUtc)}</td><td><bdi>{row.targetId}</bdi><p>{row.reason}</p></td><td>در انتظار تطبیق و تأیید مالی</td><td><a href={`/admin/api/pilot/manual-payments/${row.id}/receipt`}>دریافت مستند</a></td></tr>)}</tbody>
        </table></div> : <p>هنوز مستندی ثبت نشده است.</p>}
        <nav aria-label="صفحات مستندات">{page>1?<Link href={`/admin/payments/manual?page=${page-1}`}>صفحه قبل</Link>:null} <span>صفحه {page.toLocaleString("fa-IR")}</span> {result.hasMore&&page<10000?<Link href={`/admin/payments/manual?page=${page+1}`}>صفحه بعد</Link>:null}</nav>
      </section> : null}
    </section>
  );
}
