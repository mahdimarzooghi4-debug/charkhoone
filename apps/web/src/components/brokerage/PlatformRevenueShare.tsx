import {randomUUID} from "node:crypto";
import type {PlatformRevenue} from "@/lib/brokeragePlatformRevenue";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";
export function PlatformRevenueShare({data,manager=false,result}:{data:PlatformRevenue;manager?:boolean;result?:string}){
 const yr=data.persianMonth===1?data.persianYear-1:data.persianYear,mo=data.persianMonth===1?12:data.persianMonth-1;
 return <section className={manager?"brokerage-live-surface brokerage-section":"admin-users__create admin-brokerage-contract-share"} dir="rtl"><h2>سهم قراردادی چارخونه</h2>
  <p className="brokerage-live-note">مبلغ سهم هر توافق را جدا از سود کل منابع وارد کنید. درخواست به معنای پرداخت نیست.</p>
  {result==="saved"?<p role="status">درخواست پرداخت سهم ثبت شد.</p>:result==="error"?<p role="alert">درخواست ثبت نشد؛ توافق، دوره و مبلغ را بررسی کنید.</p>:null}
  {manager&&data.agreements.length===0&&<p role="status">هنوز قرارداد مالی برای این کارگزاری ثبت نشده است. پس از ثبت قرارداد در پنل مدیریت، می‌توانید سهم توافق‌شده را ثبت کنید.</p>}
  {manager&&data.agreements.length>0&&<form className="brokerage-documentary-form" method="post" action={"/partner/brokerage/"+data.brokerageId+"/platform-revenue"}>
   <input type="hidden" name="id" value={randomUUID()}/>
   <label>توافق مالی<select name="agreementId" required defaultValue=""><option value="" disabled>انتخاب توافق</option>{data.agreements.map(a=><option key={a.id} value={a.id}>{a.contractReference} ({Number(a.ratePercent).toLocaleString("fa-IR")}٪)</option>)}</select></label>
   <label>سال شمسی<input name="year" required inputMode="numeric" defaultValue={yr.toLocaleString("fa-IR",{useGrouping:false})}/></label>
   <label>ماه<select name="month" defaultValue={mo}>{Array.from({length:12},(_,i)=><option key={i+1} value={i+1}>{(i+1).toLocaleString("fa-IR")}</option>)}</select></label>
   <label>مبلغ سهم (تومان)<input name="amountToman" required inputMode="numeric" placeholder="مبلغ توافق‌شده"/></label>
   <label className="brokerage-documentary-wide brokerage-documentary-confirm"><input name="confirm" required type="checkbox" value="yes"/> مبلغ و توافق را تأیید می‌کنم</label>
   <button type="submit" className="brokerage-live-action">ثبت درخواست پرداخت سهم</button>
  </form>}
  {data.items.length>0?<div className={manager?"brokerage-table-wrap":"admin-users__table-wrap"}><table className={manager?"brokerage-live-table":"admin-users__live-table"}><thead><tr><th>توافق</th><th>دوره</th><th>سهم ثبت‌شده</th><th>وضعیت</th></tr></thead><tbody>{data.items.map(r=><tr key={r.id}><td>{r.contractReference}</td><td>{r.persianYear.toLocaleString("fa-IR",{useGrouping:false})}/{r.persianMonth.toLocaleString("fa-IR")}</td><td><bdi>{displayMoneyRial(r.amountRial)}</bdi></td><td>{r.confirmedAtUtc?"پرداخت تأییدشده":"در انتظار پرداخت"}</td></tr>)}</tbody></table></div>:<p>هنوز سهمی برای پرداخت ثبت نشده است.</p>}
  {data.hasMore&&<p>۱۰۰ درخواست اخیر نمایش داده شده‌اند.</p>}
 </section>;
}
