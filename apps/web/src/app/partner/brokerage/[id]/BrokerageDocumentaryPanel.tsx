import Link from "next/link";
import { randomUUID } from "node:crypto";
import PersianDateField from "@/components/admin/PersianDateField";
import { documentaryId,documentaryPage,documentaryDisplay,documentaryDate,documentaryDirection } from "@/lib/brokerageDocumentaryData";
import { documentaryRequest } from "../documentaryApi";

export async function BrokerageDocumentaryPanel({id,query}:{id:string;query:{page?:string;requestId?:string;result?:string;recordedId?:string}}){
 const page=documentaryPage(query.page),result=await documentaryRequest(id,page);
 const base="/partner/brokerage/"+id+"/receive-transfer";
 if(!result||"recorded" in result)return <section className="brokerage-live-surface brokerage-section"><h2>دریافت و پرداخت</h2><p role="status">ثبت و مشاهده مستندات مالی هنوز در دسترس نیست.</p></section>;
 const requestId=documentaryId(query.requestId)?query.requestId:randomUUID();
 return <section className="brokerage-live-surface brokerage-section">
  <div className="brokerage-payment-mode"><div><h2>پرداخت آنلاین</h2><p>در حال حاضر پرداخت آنلاین فعال نیست.</p></div><Link className="brokerage-live-action" href={"/partner/brokerage/"+id+"/agreements"}>منابع و سود</Link></div>
  <h2>ثبت مستند پرداخت خارج از سامانه</h2><p>فقط برای ثبت رسید پرداختی که قبلاً انجام شده است.</p>
  {query.result==="recorded"&&result.items.some(e=>e.id===query.recordedId)?<p role="status">مستند ثبت شد؛ در انتظار بررسی و تطبیق مالی.</p>:null}
  {query.result==="error"?<p role="alert">ثبت تأیید نشد. مجوز و شماره مرجع را بررسی کنید و دوباره تلاش کنید.</p>:null}
  {result.grants.length>0?<form className="brokerage-live-card brokerage-documentary-form" method="post" encType="multipart/form-data" action={"/partner/brokerage/"+id+"/documentary-submit"}>
    <input type="hidden" name="id" value={requestId}/>
    <label className="brokerage-documentary-wide">نوع عملیات و طرف مجاز <select name="grantId" required defaultValue=""><option value="" disabled>انتخاب کنید</option>{result.grants.map(g=><option key={g.id} value={g.id}>{documentaryDirection(g.direction)} · طرف: {documentaryDisplay(g.counterpartyName)} · بانک رسید: {documentaryDisplay(g.issuerName)} · سقف {documentaryDisplay(g.maxAmountRial)} ریال</option>)}</select></label>
    <label>شماره مرجع بانکی <input name="bankReference" required maxLength={120}/></label>
    <label>مبلغ به ریال <input name="amountRial" required inputMode="decimal" maxLength={25}/></label>
    <PersianDateField name="paidAtLocal" label="تاریخ و زمان دریافت یا پرداخت (شمسی، وقت تهران)" required withTime/>
    <label>روش <select name="method" required><option value="transfer">واریز بانکی</option><option value="paya">پایا</option><option value="satna">ساتنا</option><option value="cash">نقدی با سند بانکی</option></select></label>
    <label>مستند بانکی (PDF یا تصویر، تا ۲ مگابایت) <input name="receipt" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" required/></label>
    <label className="brokerage-documentary-wide">شرح مستند <textarea name="reason" required maxLength={700}/></label>
    <label className="brokerage-documentary-confirm brokerage-documentary-wide"><input type="checkbox" name="confirm" value="yes" required/> تأیید می‌کنم که مستند مربوط به عملیات واقعی خارج از سامانه است و برای بررسی مالی ثبت می‌شود.</label>
    <button className="brokerage-live-action brokerage-documentary-wide" type="submit">ثبت مستند</button>
  </form>:<p role="status">مجوز ثبت مستند برای این حساب در این صفحه موجود نیست.</p>}
  <div className="brokerage-live-heading"><h2>سوابق ثبت‌شده</h2><a href={"/partner/brokerage/"+id+"/reports/brokerage-evidence"} className="brokerage-live-action brokerage-compact-export">خروجی اکسل</a></div>
  {result.items.length?<div className="brokerage-table-wrap"><table className="brokerage-live-table"><thead><tr><th>نوع</th><th>طرف مقابل</th><th>بانک رسید</th><th>شماره مرجع</th><th>مبلغ (ریال)</th><th>تاریخ</th><th>وضعیت</th></tr></thead><tbody>{result.items.map(e=><tr key={e.id}><td>{documentaryDirection(e.direction)}</td><td>{documentaryDisplay(e.counterpartyName)}</td><td>{documentaryDisplay(e.issuerName)}</td><td><bdi>{documentaryDisplay(e.bankReference)}</bdi></td><td><bdi>{documentaryDisplay(e.amountRial)}</bdi></td><td>{documentaryDate(e.paidAtUtc)}</td><td>در انتظار تطبیق</td></tr>)}</tbody></table></div>:<p role="status">هنوز مستندی در این صفحه ثبت نشده است.</p>}
  <nav aria-label="صفحات مستندات">{page>1?<Link href={base+"?page="+(page-1)}>صفحه قبل</Link>:null} <span>صفحه {page.toLocaleString("fa-IR")}</span> {result.hasMore&&page<10000?<Link href={base+"?page="+(page+1)}>صفحه بعد</Link>:null}</nav>
 </section>;
}
