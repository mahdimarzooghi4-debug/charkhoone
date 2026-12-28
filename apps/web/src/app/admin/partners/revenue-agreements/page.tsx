import Link from "next/link";
import PersianDateField from "@/components/admin/PersianDateField";
import { randomUUID } from "node:crypto";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

type Agreement={id:string;contractReference:string;ratePercent:string;startsOn:string;endsOn:string|null;recordedAtUtc:string};
type Data={partnerId:string;partnerName:string;kind:string;page:number;hasMore:boolean;items:Agreement[]};
const uuid=/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
const formatDate=(date:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"UTC"}).format(new Date(date+"T00:00:00Z"));

export default async function RevenueAgreementsPage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}){
 if(isAdminPreviewMode()||(await readAdminPanelAccess()).mode!=="admin")return <p role="alert">دسترسی تأیید نشد.</p>;
 const query=await searchParams;
 const kind=query.kind,partner=query.partner;
 if((kind!=="banks"&&kind!=="brokerages")||typeof partner!=="string"||!uuid.test(partner))return <p role="alert">ابتدا همکار را از فهرست انتخاب کنید.</p>;
 const n=typeof query.page==="string"?Number(query.page):1;
 const page=Number.isSafeInteger(n)&&n>=1&&n<=10000?n:1;
 let data:Data;
 try{data=await pilotApiRequest<Data>(`/api/v1/pilot/settings/revenue-agreements/${kind}/${partner}?page=${page}`);}
 catch{return <p role="alert">قراردادهای مالی این همکار در دسترس نیستند.</p>;}
 const href=(number:number)=>`/admin/partners/revenue-agreements?kind=${kind}&partner=${partner}&page=${number}`;
 return <section className="admin-users admin-partner-directory admin-revenue-agreement-workspace" dir="rtl">
 <header className="admin-users__header"><div className="admin-users__heading"><h1>قراردادهای مالی {data.partnerName}</h1><p>{kind==="banks"?"مبنای سهم: پرداخت‌های مشمول سهم بانک":"مبنای سهم: درآمد مشمول قرارداد کارگزاری"}</p></div><Link className="admin-flow-button admin-flow-button--secondary" href={`/admin/partners?kind=${kind}`}>بازگشت به همکاران <span dir="ltr" aria-hidden="true">‹</span></Link></header>
 {query.result==="saved"?<p role="status">قرارداد ثبت شد.</p>:query.result==="error"?<p role="alert">ثبت تأیید نشد؛ شماره قرارداد و اطلاعات را بررسی کنید.</p>:null}
 <section className="admin-users__create"><h2>ثبت قرارداد همکاری</h2>
 <form method="post" action="/admin/api/partners/revenue-agreements" className="admin-users__create-form admin-revenue-agreement-form">
 <input type="hidden" name="kind" value={kind}/><input type="hidden" name="partnerId" value={partner}/><input type="hidden" name="id" value={randomUUID()}/>
 <label>شماره یا مرجع قرارداد<input name="contractReference" maxLength={120} required/></label>
 <label>درصد سهم چارخونه<input name="ratePercent" inputMode="decimal" maxLength={8} required placeholder={kind==="banks"?"۲":"۲٫۵"}/></label>
 <PersianDateField label="تاریخ شروع (شمسی)" name="startsOn" required/>
 <PersianDateField label="تاریخ پایان (شمسی، اختیاری)" name="endsOn"/>
 <button type="submit">ثبت قرارداد</button></form>
 <small>هر قرارداد نرخ مستقل دارد. توافق ثبت‌شده تغییر نمی‌کند؛ الحاقیه با مرجع مستقل ثبت شود. این ثبت به معنای وصول درآمد نیست.</small></section>
 <div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>مرجع قرارداد</th><th>سهم چارخونه</th><th>شروع</th><th>پایان</th></tr></thead><tbody>
 {data.items.map(item=><tr key={item.id}><td>{item.contractReference}</td><td>{Number(item.ratePercent).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</td><td>{formatDate(item.startsOn)}</td><td>{item.endsOn?formatDate(item.endsOn):"نامحدود"}</td></tr>)}
 {data.items.length===0&&<tr><td colSpan={4}>قراردادی ثبت نشده است.</td></tr>}</tbody></table></div>
 <footer className="admin-users__live-footer">{page>1&&<Link href={href(page-1)}>صفحه قبل</Link>}{data.hasMore&&<Link href={href(page+1)}>صفحه بعد</Link>}</footer>
 </section>;
}
