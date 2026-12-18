import Link from "next/link";
import PaymentSectionNav from "../PaymentSectionNav";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest } from "@/lib/pilotOperations";
import { dashboardRial } from "@/lib/adminDashboardValues";

const sourceLabels:Record<string,string>={
 "platform-revenue-membership":"حق عضویت",
 "platform-revenue-owner-fee":"کارمزد مالک",
 "platform-revenue-bank-fee":"سهم از بانک",
 "platform-revenue-brokerage-share":"سهم از کارگزاری",
};
type Revenue={page:number;hasMore:boolean;classifiedAccountsExist:boolean;allSourcesConfigured:boolean;totalRial:string;
 sources:{code:string;configured:boolean;netRial:string|null}[];
 items:{id:string;code:string;contractId:string|null;referenceType:string;referenceId:string;journalId:string;occurredAtUtc:string;amountRial:string}[]};

export default async function RevenuePage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}){
 const access=await readAdminPanelAccess();
 if(access.mode==="denied"||access.mode==="staff"||isAdminPreviewMode())return <p role="alert">گزارش واقعی درآمد تنها در محیط عملیاتی برای مدیر مجاز در دسترس است.</p>;
 const query=await searchParams;
 const n=typeof query.page==="string"?Number(query.page):1;
 const page=Number.isSafeInteger(n)&&n>=1&&n<=10000?n:1;
 let data:Revenue|null=null;
 try{data=await pilotApiRequest<Revenue>(`/api/v1/pilot/settings/revenue?page=${page}`,{signal:AbortSignal.timeout(10000)});}catch{}
 return <section className="admin-payments" dir="rtl"><header className="admin-payments__header"><div className="admin-payments__heading"><h1>درآمدهای چارخونه</h1><p>سندهای ثبت‌شده در حساب‌های اختصاصی درآمد؛ بدون احتساب اصل منابع بانک، صندوق یا آورده مستأجر.</p></div></header>
 <PaymentSectionNav active="revenue"/>
 {!data?<p role="alert">ارتباط با دفتر مالی برقرار نشد.</p>:<>
 {!data.allSourcesConfigured&&<p role="status">برخی حساب‌های درآمد هنوز تعریف نشده‌اند؛ جمع زیر فقط اسناد ثبت‌شده در حساب‌های موجود را نشان می‌دهد.</p>}
 <section className="admin-payments__metrics">{data.sources.map(x=><article className="admin-payments__metric" key={x.code}><span>{sourceLabels[x.code]??x.code}</span><strong>{x.configured&&x.netRial!==null?dashboardRial(x.netRial):"حساب تعریف نشده"}</strong></article>)}<article className="admin-payments__metric"><span>{data.allSourcesConfigured?"خالص اسناد درآمدی":"جمع اسناد درآمدی موجود"}</span><strong>{data.classifiedAccountsExist?dashboardRial(data.totalRial):"قابل تأیید نیست"}</strong></article></section>
 <section className="admin-payments__table-card"><table className="admin-users__live-table"><thead><tr><th>منبع</th><th>مبلغ (ریال)</th><th>تاریخ</th><th>شناسه سند</th><th>مرجع</th></tr></thead><tbody>{data.items.map(x=><tr key={x.id}><td>{sourceLabels[x.code]??x.code}</td><td>{dashboardRial(x.amountRial)}</td><td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(x.occurredAtUtc))}</td><td>{x.journalId}</td><td>{x.contractId??x.referenceId}</td></tr>)}</tbody></table>
 {!data.items.length&&<p>سندی برای نمایش وجود ندارد.</p>}
 <nav>{page>1&&<Link href={`?page=${page-1}`}>صفحه قبل</Link>} {data.hasMore&&<Link href={`?page=${page+1}`}>صفحه بعد</Link>}</nav></section></>}
 </section>;
}
