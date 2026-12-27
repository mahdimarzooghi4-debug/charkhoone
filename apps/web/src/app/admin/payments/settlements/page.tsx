import { adminUserDigits } from "@/lib/adminUserDisplay";
import Link from "next/link";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { getPilotSettlements, type SettlementLeg } from "@/lib/pilotOperations";
import { dashboardRial } from "@/lib/adminDashboardValues";
import PaymentSectionNav from "../PaymentSectionNav";

type Query = Record<string,string|string[]|undefined>;
const first = (value:Query[string])=>Array.isArray(value)?value[0]:value;
const labels:Record<string,string> = {NotRequired:"نیاز نیست",Pending:"در انتظار",Unknown:"نامشخص",Failed:"ناموفق",Succeeded:"موفق",Completed:"تکمیل‌شده"};
const date = (value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(value));

function Leg({title,amount,status,reference,journal}:{title:string;amount?:string|null;status?:string|null;reference?:string|null;journal?:string|null}) {
  const tone = status==="Succeeded"||status==="Completed"?"success":status==="Failed"?"danger":status==="Pending"||status==="Unknown"?"warning":"neutral";
  return <div className="admin-payments__leg"><strong>{title}</strong>
    <span>{amount!=null?dashboardRial(amount):"مبلغ ثبت نشده"}</span>
    <span className={`admin-payments__badge admin-payments__badge--${tone}`}>{status ? (labels[status]??status) : "مدرک بازگشت ثبت نشده"}</span>
    {reference?<small>مرجع: <bdi>{adminUserDigits(reference)}</bdi></small>:null}
    {journal?<small>سند حسابداری ثبت‌شده</small>:null}
  </div>;
}

export default async function AdminSettlementsPage({searchParams}:{searchParams:Promise<Query>}) {
  if ((await readAdminPanelAccess()).mode!=="admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const query = await searchParams;
  const kind = first(query.kind)==="cancellation"?"cancellation":"normal";
  const raw = Number(first(query.page)??"1");
  const page = Number.isSafeInteger(raw)&&raw>=1&&raw<=10000?raw:1;
  let result:Awaited<ReturnType<typeof getPilotSettlements>>|undefined;
  try {result=await getPilotSettlements(kind,page);} catch {/* do not present samples or a false zero */}
  const href=(n:number)=>`/admin/payments/settlements?kind=${kind}&page=${n}`;
  function row(item:SettlementLeg) {
    return <tr key={item.id}>
      <td>قرارداد ثبت‌شده<small>تسویه ثبت‌شده</small></td>
      <td><Leg title="برگشت اصل سرمایه بانک" amount={item.bankAmountRial} status={item.bankStatus} reference={item.bankReference} journal={item.bankJournalEntryId}/></td>
      <td>{kind==="normal"?<Leg title="مانده مستأجر" amount={item.tenantAmountRial} status={item.tenantStatus} reference={item.tenantReference} journal={item.tenantJournalEntryId}/>:<Leg title="تسویه مالک (ابطال)" amount={item.ownerAmountRial} status={item.ownerStatus} reference={item.ownerReference} journal={item.ownerJournalEntryId}/>}</td>
      <td>{date(item.updatedAtUtc)}</td></tr>;
  }
  return <section className="admin-payments" data-name="Admin / Payments / Settlements">
    <header className="admin-payments__header"><div className="admin-payments__heading"><h1>مدیریت تسویه‌ها</h1><p>مشاهده مراحل ثبت‌شده تسویه قراردادها و شواهد هر مسیر مالی</p></div></header>
    <PaymentSectionNav active="settlements"/>
    <section className="admin-payments__controls"><nav className="admin-payments__filters" aria-label="نوع تسویه">
      <Link aria-current={kind==="normal"?"page":undefined} className={`admin-payments__filter admin-payments__filter--${kind==="normal"?"active":"neutral"}`} href="/admin/payments/settlements?kind=normal">پایان قرارداد</Link>
      <Link aria-current={kind==="cancellation"?"page":undefined} className={`admin-payments__filter admin-payments__filter--${kind==="cancellation"?"active":"neutral"}`} href="/admin/payments/settlements?kind=cancellation">ابطال قرارداد</Link>
    </nav>{result&&<a className="admin-payments__action admin-payments__action--secondary" href={"/admin/reports/admin-settlement-"+kind}>خروجی اکسل</a>}<p className="admin-payments__source-note">وضعیت هر مسیر مستقل است؛ ثبت تسویه مالک به معنای برگشت اصل سرمایه بانک نیست.</p></section>
    {!result?<section className="admin-payments__table-card admin-payments__state-card" role="alert"><h2>اطلاعات تسویه در دسترس نیست</h2><p>با دسترسی معتبر دوباره تلاش کنید.</p></section>:
      <section className="admin-payments__table-card"><div className="admin-payments__table-wrap"><table className="admin-payments__real-table"><thead><tr><th>قرارداد / تسویه</th><th>اصل سرمایه بانک</th><th>{kind==="normal"?"مانده مستأجر":"تسویه مالک"}</th><th>آخرین به‌روزرسانی</th></tr></thead><tbody>
        {result.items.map(row)}{result.items.length===0?<tr><td colSpan={4} className="admin-payments__real-empty">۰ تسویه در این صفحه</td></tr>:null}</tbody></table></div>
        <footer className="admin-payments__footer"><nav className="admin-payments__pagination" aria-label="صفحه‌بندی تسویه‌ها">
          {page>1?<Link href={href(page-1)}>قبلی</Link>:<span>قبلی</span>}<strong>{page.toLocaleString("fa-IR")}</strong>{result.hasMore&&page<10000?<Link href={href(page+1)}>بعدی</Link>:<span>بعدی</span>}
        </nav><p>{result.items.length.toLocaleString("fa-IR")} تسویه در صفحه جاری</p></footer>
      </section>}
    <p className="admin-payments__source-note">این فهرست فقط شواهد ثبت‌شده در گردش کار قرارداد را نمایش می‌دهد؛ پرداخت یا تأیید جدید ایجاد نمی‌کند.</p>
  </section>;
}
