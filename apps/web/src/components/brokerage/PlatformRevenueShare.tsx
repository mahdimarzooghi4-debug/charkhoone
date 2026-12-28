import {randomUUID} from "node:crypto";
import type {PlatformRevenue} from "@/lib/brokeragePlatformRevenue";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";
export function PlatformRevenueShare({data,manager=false,result}:{data:PlatformRevenue;manager?:boolean;result?:string}){
 const yr=data.persianMonth===1?data.persianYear-1:data.persianYear,mo=data.persianMonth===1?12:data.persianMonth-1;
 const money=(v:bigint)=>displayMoneyRial(v.toString());
 const due=data.items.filter(r=>r.declaredByAdmin&&!r.confirmedAtUtc).reduce((sum,r)=>sum+BigInt(r.amountRial),0n);
 return <section className={manager?"brokerage-live-surface brokerage-section":"admin-users__create admin-brokerage-contract-share"} dir="rtl">
  <h2>{manager?"سهم قابل پرداخت چارخونه":"تعیین مبلغ سهم چارخونه"}</h2>
  <p className="brokerage-live-note">{manager?"مبالغ هر دوره توسط مدیر چارخونه تعیین می‌شوند. مبلغ قابل تغییر نیست؛ پرداخت پس از تأیید واقعی ثبت می‌شود.":"مبلغ سهم هر توافق را برای دوره مورد نظر تعیین کنید. کارگزاری تنها مبلغ تعیین‌شده را مشاهده و پرداخت می‌کند."}</p>
  {result==="saved"?<p role="status">{manager?"درخواست پرداخت سهم ثبت شد.":"مبلغ سهم برای کارگزاری ثبت شد."}</p>:result==="error"?<p role="alert">ثبت انجام نشد؛ وضعیت توافق یا دوره را بررسی کنید.</p>:null}
  {manager&&<div className="brokerage-share-summary"><span>مجموع سهم قابل پرداخت در این فهرست</span><strong>{money(due)}</strong></div>}
  {!manager&&data.agreements.length===0&&<p role="status">هنوز قرارداد مالی برای این کارگزاری ثبت نشده است.</p>}
  {!manager&&data.agreements.length>0&&<form className="admin-users__create-form admin-revenue-agreement-form" method="post" action="/admin/api/partners/platform-revenue">
   <input type="hidden" name="partner" value={data.brokerageId}/><input type="hidden" name="id" value={randomUUID()}/>
   <label>توافق مالی<select name="agreementId" required defaultValue=""><option value="" disabled>انتخاب توافق</option>{data.agreements.map(a=><option key={a.id} value={a.id}>{a.contractReference} ({Number(a.ratePercent).toLocaleString("fa-IR")}٪)</option>)}</select></label>
   <label>سال شمسی<input name="year" required inputMode="numeric" defaultValue={yr.toLocaleString("fa-IR",{useGrouping:false})}/></label>
   <label>ماه<select name="month" defaultValue={mo}>{Array.from({length:12},(_,i)=><option key={i+1} value={i+1}>{(i+1).toLocaleString("fa-IR")}</option>)}</select></label>
   <label>مبلغ سهم (تومان)<input name="amountToman" required inputMode="numeric" placeholder="مبلغ قابل پرداخت"/></label>
   <label className="admin-share-confirm"><input name="confirm" required type="checkbox" value="yes"/> مبلغ و توافق را تأیید می‌کنم</label>
   <button type="submit" className="admin-flow-button admin-flow-button--primary">ثبت مبلغ سهم</button>
  </form>}
  {data.items.length>0?<div className={manager?"brokerage-table-wrap":"admin-users__table-wrap"}><table className={manager?"brokerage-live-table":"admin-users__live-table"}><thead><tr><th>توافق</th><th>دوره</th><th>مبلغ سهم</th><th>وضعیت</th>{manager&&<th>عملیات</th>}</tr></thead><tbody>{data.items.map(r=><tr key={r.id}><td>{r.contractReference}</td><td>{r.persianYear.toLocaleString("fa-IR",{useGrouping:false})}/{r.persianMonth.toLocaleString("fa-IR")}</td><td><strong><bdi>{displayMoneyRial(r.amountRial)}</bdi></strong></td><td>{r.confirmedAtUtc?"پرداخت تأییدشده":!r.declaredByAdmin?"سابقه قدیمی؛ نیازمند بررسی":r.paymentRequested?"در انتظار پرداخت":"قابل پرداخت"}</td>{manager&&<td>{r.declaredByAdmin&&!r.paymentRequested&&!r.confirmedAtUtc?<form method="post" action={"/partner/brokerage/"+data.brokerageId+"/platform-revenue"}><input type="hidden" name="declarationId" value={r.id}/><button type="submit" className="brokerage-live-action">ثبت درخواست پرداخت</button></form>:null}</td>}</tr>)}</tbody></table></div>:<p>{manager?"هنوز سهمی از طرف مدیر چارخونه تعیین نشده است.":"هنوز مبلغ سهمی ثبت نشده است."}</p>}
  {manager&&<small>در حال حاضر ثبت درخواست، به معنای پرداخت وجه نیست.</small>}
  {data.hasMore&&<p>۱۰۰ مورد اخیر نمایش داده شده‌اند.</p>}
 </section>;
}
