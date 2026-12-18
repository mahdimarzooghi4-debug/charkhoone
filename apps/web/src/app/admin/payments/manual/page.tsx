import Link from "next/link";
import { randomUUID } from "node:crypto";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { listManualEvidence, type ManualEvidencePage } from "@/lib/adminManualPayment";
import { dashboardRial } from "@/lib/adminDashboardValues";

type Query = Record<string,string|string[]|undefined>;
const first = (v:Query[string]) => Array.isArray(v)?v[0]:v;
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const typeLabels: Record<string,string> = {tenant:"پرداخت مستأجر",owner:"تسویه مالک",partner:"تسویه شریک"};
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
  return (
    <section className="admin-manual-payment" data-node-id="730:12" data-name="Admin / Manual Payment">
      <header className="admin-manual-payment__header">
        <Link className="admin-manual-payment__back" href="/admin/payments">بازگشت به پرداخت‌ها</Link>
        <div><h1>ثبت پرداخت دستی</h1><p>ثبت مستند پرداخت خارج از مسیر خودکار، بدون تغییر وضعیت یا مانده مالی</p></div>
      </header>
      {first(query.result) === "recorded" && result?.items.some(row=>row.id === first(query.recordedId)) ? <p role="status">مستند ثبت شد؛ در انتظار تطبیق و تأیید مالی است.</p> : null}
      {first(query.result) === "error" ? <p role="alert">ثبت تأیید نشد. شناسه‌ها و شماره مرجع را بررسی کنید؛ برای تلاش مجدد همان شناسه درخواست حفظ شده است.</p> : null}
      {!canSubmit ? <section className="admin-manual-payment__card" role="status">مسیر ثبت مستند یا ارتباط امن هنوز فعال یا در دسترس نیست. <Link href="/admin/payments">مشاهده تراکنش‌ها</Link></section> :
        <form className="admin-manual-payment__card" action="/admin/api/pilot/manual-payments" method="post" encType="multipart/form-data">
          <div className="admin-manual-payment__intro"><h2>اطلاعات و مستند پرداخت</h2><p>ثبت اطلاعات به معنای تأیید پرداخت نیست.</p></div>
          <input type="hidden" name="id" value={requestId}/>
          <div className="admin-manual-payment__grid">
            <label><span>نوع پرداخت</span><select name="paymentType" required defaultValue="tenant"><option value="tenant">پرداخت مستأجر</option><option value="owner">تسویه مالک</option><option value="partner">تسویه شریک</option></select></label>
            <label><span>نوع مقصد</span><select name="targetKind" required defaultValue="case"><option value="case">پرونده</option><option value="banks">بانک</option><option value="organizations">سازمان</option><option value="brokerages">کارگزاری</option></select></label>
            <label><span>شناسه پرونده یا همکار</span><input name="targetId" dir="ltr" required maxLength={36} placeholder="UUID"/><small><Link href="/admin/cases">فهرست پرونده‌ها</Link> · <Link href="/admin/partners">فهرست همکاران</Link></small></label>
            <label><span>شناسه بانک صادرکننده رسید</span><input name="issuerBankId" dir="ltr" required maxLength={36} placeholder="UUID بانک ثبت‌شده"/><small><Link href="/admin/partners?kind=banks">فهرست بانک‌ها</Link></small></label>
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
        </form>}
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
