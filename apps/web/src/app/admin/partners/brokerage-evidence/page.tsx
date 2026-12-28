import Link from "next/link";
import { randomUUID } from "node:crypto";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest } from "@/lib/pilotOperations";
import { listPartners,formatPartnerCode } from "@/lib/adminPartnerDirectory";
import { documentaryId,documentaryPage,parseDocumentaryPage,documentaryDisplay,documentaryDate,documentaryDirection } from "@/lib/brokerageDocumentaryData";
export const dynamic="force-dynamic";
export default async function AdminBrokerageEvidence({searchParams}:{searchParams:Promise<{partner?:string;manager?:string;page?:string;issuerPage?:string;counterpartyPage?:string;result?:string}>}){
 const q=await searchParams,partner=q.partner,manager=q.manager;
 if((await readAdminPanelAccess()).mode!=="admin"||isAdminPreviewMode()||process.env.CHARKHOONE_ADMIN_BROKERAGE_DOCUMENTARY_ENABLED!=="true"||!documentaryId(partner)||!documentaryId(manager))return <p role="alert">دسترسی تأیید نشد.</p>;
 const page=documentaryPage(q.page),issuerPage=documentaryPage(q.issuerPage),counterpartyPage=documentaryPage(q.counterpartyPage);
 const base="/api/v1/pilot/brokerage-documentary/"+partner+"/managers/"+manager;
 const result=await pilotApiRequest<unknown>(base+"?page="+page).then(x=>parseDocumentaryPage(x,partner,page,manager)).catch(()=>null);
 const [issuers,counterparties]=result?await Promise.all([listPartners("banks",issuerPage).catch(()=>null),listPartners("banks",counterpartyPage).catch(()=>null)]):[null,null];
 const url=(p:number,i:number,c:number)=>"/admin/partners/brokerage-evidence?"+new URLSearchParams({partner,manager,page:String(p),issuerPage:String(i),counterpartyPage:String(c)}).toString();
 return <section className="admin-users admin-users--staff-management" dir="rtl">
 <header className="admin-users__header"><div className="admin-users__heading"><h1>مجوز و مستندات دریافت و پرداخت کارگزاری</h1><p>ثبت مستندات خارجی برای همان مدیر و کارگزاری؛ بدون عملیات مالی یا تسویه</p></div><Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/partners/brokerage-people?partner="+partner}>بازگشت به مدیریت کارگزاری <span dir="ltr" aria-hidden="true">‹</span></Link></header>
 {q.result==="saved"?<p className="admin-flow-notice" role="status">مجوز ثبت شد.</p>:q.result==="error"?<p role="alert">درخواست تأیید نشد؛ وضعیت مجوز و عضویت مدیر را بررسی کنید.</p>:null}
 {!result?<p role="alert">دسترسی یا اطلاعات واقعی تأیید نشد.</p>:<>
 <section className="admin-flow-card admin-users__create"><h2>اعطای مجوز ثبت مستند</h2><p>فقط براساس مجوز یا سند معتبر خارج از چارخونه. سقف تعیین‌شده مربوط به مبلغ هر مستند است، نه مجوز انتقال وجه.</p>
 {issuers&&counterparties&&issuers.items.length>0&&counterparties.items.length>0?<form method="post" action="/admin/api/partners/brokerage-evidence" className="admin-permission-action" style={{display:"grid",gap:"1rem",maxWidth:"760px"}}>
 <input type="hidden" name="partner" value={partner}/><input type="hidden" name="manager" value={manager}/><input type="hidden" name="action" value="grant"/><input type="hidden" name="id" value={randomUUID()}/><input type="hidden" name="payId" value={randomUUID()}/>
 <label>بانک صادرکننده رسید <select name="issuerBankId" required defaultValue=""><option disabled value="">انتخاب کنید</option>{issuers.items.filter(x=>documentaryId(x.id)).map(x=><option key={x.id} value={x.id}>{documentaryDisplay(x.name)} · {formatPartnerCode(x.partnerCode,"banks")}</option>)}</select></label>
 <nav aria-label="صفحات بانک صادرکننده">{issuerPage>1?<Link href={url(page,issuerPage-1,counterpartyPage)}>قبلی</Link>:null} <span>صفحه {issuerPage.toLocaleString("fa-IR")}</span> {issuers.hasMore&&issuerPage<10000?<Link href={url(page,issuerPage+1,counterpartyPage)}>بعدی</Link>:null}</nav>
 <label>بانک طرف مقابل <select name="counterpartyBankId" required defaultValue=""><option disabled value="">انتخاب کنید</option>{counterparties.items.filter(x=>documentaryId(x.id)).map(x=><option key={x.id} value={x.id}>{documentaryDisplay(x.name)} · {formatPartnerCode(x.partnerCode,"banks")}</option>)}</select></label>
 <nav aria-label="صفحات بانک طرف مقابل">{counterpartyPage>1?<Link href={url(page,issuerPage,counterpartyPage-1)}>قبلی</Link>:null} <span>صفحه {counterpartyPage.toLocaleString("fa-IR")}</span> {counterparties.hasMore&&counterpartyPage<10000?<Link href={url(page,issuerPage,counterpartyPage+1)}>بعدی</Link>:null}</nav>
 <fieldset><legend>نوع عملیات</legend><label className="ck-inline-check"><input type="checkbox" name="direction" value="receive"/> دریافت</label> <label className="ck-inline-check"><input type="checkbox" name="direction" value="pay"/> پرداخت</label></fieldset>
 <label>سقف مبلغ هر مستند به ریال <input name="maxAmountRial" inputMode="decimal" maxLength={25} required/></label>
 <label>مرجع مجوز یا سند معتبر <input name="authorizationReference" maxLength={120} required/></label>
 <label className="ck-inline-check"><input type="checkbox" name="confirm" value="yes" required/> این مجوز فقط برای ثبت مستند واقعی در انتظار تطبیق مالی صادر می‌شود.</label>
 <button className="admin-flow-button admin-flow-button--primary" type="submit">اعطای مجوز ثبت مستند</button></form>:<p role="alert">فهرست بانک‌های معتبر در دسترس نیست.</p>}</section>
 <section className="admin-users__create"><h2>مجوزهای ثبت‌شده</h2><div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>نوع</th><th>بانک رسید</th><th>طرف مقابل</th><th>سقف (ریال)</th><th>مرجع مجوز</th><th>وضعیت</th><th>عملیات</th></tr></thead><tbody>
 {result.grants.map(g=><tr key={g.id}><td>{documentaryDirection(g.direction)}</td><td>{documentaryDisplay(g.issuerName)}</td><td>{documentaryDisplay(g.counterpartyName)}</td><td>{documentaryDisplay(g.maxAmountRial)}</td><td>{documentaryDisplay(g.authorizationReference)}</td><td>{g.available?"فعال":g.revokedAtUtc?"لغو شده":"نامعتبر"}</td><td>{g.revokedAtUtc===null?<form action="/admin/api/partners/brokerage-evidence" method="post"><input type="hidden" name="partner" value={partner}/><input type="hidden" name="manager" value={manager}/><input type="hidden" name="action" value="revoke"/><input type="hidden" name="id" value={g.id}/><label className="ck-inline-check"><input type="checkbox" name="confirm" value="yes" required/> لغو ثبت‌های آتی را تأیید می‌کنم</label><button className="admin-flow-button admin-flow-button--secondary">لغو مجوز</button></form>:null}</td></tr>)}
 {result.grants.length===0?<tr><td colSpan={7}>مجوزی ثبت نشده است.</td></tr>:null}</tbody></table></div></section>
 <section className="admin-users__create"><h2>مستندات در انتظار تطبیق مالی</h2><div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>نوع</th><th>طرف مقابل</th><th>بانک رسید</th><th>مرجع</th><th>مبلغ (ریال)</th><th>تاریخ</th><th>وضعیت</th><th>رسید</th></tr></thead><tbody>
 {result.items.map(e=><tr key={e.id}><td>{documentaryDirection(e.direction)}</td><td>{documentaryDisplay(e.counterpartyName)}</td><td>{documentaryDisplay(e.issuerName)}</td><td>{documentaryDisplay(e.bankReference)}</td><td>{documentaryDisplay(e.amountRial)}</td><td>{documentaryDate(e.paidAtUtc)}</td><td>در انتظار تطبیق</td><td><a href={"/admin/api/pilot/manual-payments/"+e.id+"/receipt"}>دریافت سند</a></td></tr>)}
 {result.items.length===0?<tr><td colSpan={8}>مستندی ثبت نشده است.</td></tr>:null}</tbody></table></div></section>
 <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>{page>1?<Link href={url(page-1,issuerPage,counterpartyPage)}>صفحه قبل</Link>:null}{result.hasMore&&page<10000?<Link href={url(page+1,issuerPage,counterpartyPage)}>صفحه بعد</Link>:null}</footer></>}
 </section>;
}
