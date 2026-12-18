import Link from "next/link";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest } from "@/lib/pilotOperations";
import { signedRevenueRial } from "@/lib/adminDashboardValues";
import "./revenue.css";

const sources = [
  ["platform-revenue-membership","حق عضویت مستأجر"],
  ["platform-revenue-owner-fee","کارمزد مالک"],
  ["platform-revenue-bank-fee","سهم از بانک"],
  ["platform-revenue-brokerage-share","سهم از کارگزاری"],
] as const;
const sourceLabel=(code:string)=>sources.find(([key])=>key===code)?.[1]??"منبع نامشخص";
type Revenue={page:number;source:string|null;hasMore:boolean;classifiedAccountsExist:boolean;allSourcesConfigured:boolean;totalRial:string;
 sources:{code:string;configured:boolean;netRial:string|null}[];
 items:{id:string;code:string;contractId:string|null;referenceType:string;referenceId:string;journalId:string;occurredAtUtc:string;amountRial:string;detail:string|null;reversalOfJournalEntryId:string|null}[]};
function url(page:number,source:string){
  const params=new URLSearchParams();
  if(source)params.set("source",source);
  if(page>1)params.set("page",String(page));
  return "/admin/revenue"+(params.size?"?"+params.toString():"");
}

export default async function RevenuePage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}){
 const access=await readAdminPanelAccess();
 if(access.mode!=="admin")return <p role="alert">دسترسی به گزارش درآمد تأیید نشد.</p>;
 const query=await searchParams;
 const n=typeof query.page==="string"?Number(query.page):1;
 const source=typeof query.source==="string"&&sources.some(([key])=>key===query.source)?query.source:"";
 const page=Number.isSafeInteger(n)&&n>=1&&n<=10000?n:1;
 let data:Revenue|null=null;
 if(!isAdminPreviewMode()){
   try{data=await pilotApiRequest<Revenue>("/api/v1/pilot/settings/revenue?"+new URLSearchParams({page:String(page),source}),{signal:AbortSignal.timeout(10000)});}catch{}
 }
 return <section className="admin-revenue" dir="rtl">
  <header className="admin-revenue__header"><div><h1>درآمدها</h1><p>خالص اسناد درآمدی ثبت‌شده، بدون احتساب اصل منابع بانک، صندوق و آورده مستأجر.</p></div><div className="admin-revenue__actions"><Link className="admin-revenue__button" href="/admin/partners?kind=banks">قراردادهای بانک‌ها</Link><Link className="admin-revenue__button" href="/admin/partners?kind=brokerages">قراردادهای کارگزاری‌ها</Link></div></header>
  {!data?<section className="admin-revenue__notice" role="status">{isAdminPreviewMode()?"گزارش مالی در محیط پیش‌نمایش غیرفعال است.":"ارتباط با دفتر مالی برقرار نشد."}{!isAdminPreviewMode()&&<a className="admin-revenue__button" href={url(page,source)}>تلاش مجدد</a>}</section>:<>
    <section className="admin-revenue__total" aria-label="جمع درآمد ثبت‌شده">
      <span>{data.allSourcesConfigured?"خالص درآمد همه منابع":"جمع درآمد حساب‌های موجود"}</span>
      <strong>{data.classifiedAccountsExist?signedRevenueRial(data.totalRial):"قابل تأیید نیست"}</strong>
      {!data.allSourcesConfigured&&<small>برخی حساب‌های درآمد هنوز تعریف نشده‌اند؛ این جمع فقط حساب‌های موجود را شامل می‌شود.</small>}
    </section>
    <section className="admin-revenue__metrics" aria-label="منابع درآمد">
      {sources.map(([code,label])=>{const entry=data.sources.find(item=>item.code===code);return <Link href={url(1,code)} aria-current={source===code?"page":undefined} className={"admin-revenue__metric"+(source===code?" admin-revenue__metric--selected":"")} key={code}><span>{label}</span><strong>{entry?.configured&&entry.netRial!==null?signedRevenueRial(entry.netRial):"حساب تعریف نشده"}</strong></Link>;})}
    </section>
    <section className="admin-revenue__ledger">
      <header className="admin-revenue__ledger-header"><h2>سوابق درآمد{source?" — "+sourceLabel(source):""}</h2><form action="/admin/revenue" method="get" className="admin-revenue__filter"><label htmlFor="revenue-source">منبع درآمد</label><select name="source" id="revenue-source" defaultValue={source}><option value="">همه منابع</option>{sources.map(([code,label])=><option key={code} value={code}>{label}</option>)}</select><button className="admin-revenue__button" type="submit">اعمال فیلتر</button></form></header>
      <div className="admin-revenue__table-scroll" tabIndex={0} role="region" aria-label="جدول اسناد درآمد">
        <table className="admin-revenue__table"><thead><tr><th scope="col">منبع</th><th scope="col">شرح مرجع</th><th scope="col">مبلغ</th><th scope="col">تاریخ</th><th scope="col">شناسه سند</th></tr></thead>
          <tbody>{data.items.map(item=><tr key={item.id}><td>{sourceLabel(item.code)}{item.reversalOfJournalEntryId&&<small>برگشت درآمد</small>}</td><td>{item.detail??"—"}<small className="admin-revenue__id" dir="ltr">{item.contractId??item.referenceId}</small></td><td className={item.amountRial.startsWith("-")?"admin-revenue__negative":undefined}>{signedRevenueRial(item.amountRial)}</td><td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(item.occurredAtUtc))}</td><td><span className="admin-revenue__id" dir="ltr">{item.journalId}</span>{item.reversalOfJournalEntryId&&<><small>سند اصلی</small><span className="admin-revenue__id" dir="ltr">{item.reversalOfJournalEntryId}</span></>}</td></tr>)}
          {!data.items.length&&<tr><td colSpan={5} className="admin-revenue__empty">سندی برای نمایش وجود ندارد.</td></tr>}</tbody>
        </table>
      </div>
      <nav className="admin-revenue__pagination" aria-label="صفحه‌بندی سوابق">{page>1&&<Link href={url(page-1,source)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>{data.hasMore&&page<10000&&<Link href={url(page+1,source)}>صفحه بعد</Link>}</nav>
    </section>
  </>}
 </section>;
}
