import {payoutStatus,payoutPurpose,type PayoutSchedule} from "@/lib/structuredPayoutData";
import {structuredMonth} from "@/lib/structuredCollectionData";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";
import styles from "./structuredCollectionSchedule.module.css";
const formatDate=(date:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(date));
export function StructuredPayoutScheduleCard({schedule,requestPath,canSubmit,query}:{schedule:PayoutSchedule;requestPath:string;canSubmit:boolean;query:Record<string,string|string[]|undefined>}){
 const month=structuredMonth(query.payoutMonth),purpose=query.payoutPurpose;
 const reported=payoutPurpose(purpose)?schedule.items.find(i=>i.contractMonthNumber===month&&i.purpose===purpose):undefined;
 return <section className={styles.card} dir="rtl" aria-label="برنامه واریز به مالک و بانک">
  <h2>برنامه واریز به مالک و بانک</h2>
  <p className={styles.note}>مبلغ هر ماه طبق شرایط همین قرارداد تعیین شده است. ثبت درخواست، به معنی واریز وجه یا تأیید پرداخت نیست.</p>
  {query.payoutResult==="recorded"&&reported?.requestId?<p role="status" className={styles.notice}>{reported.confirmedAtUtc?"پرداخت در سوابق مالی تأیید شده است.":"درخواست پرداخت ثبت شده است و هنوز پرداخت تأیید نشده است."}</p>:
   query.payoutResult==="unconfirmed"?<p role="alert" className={styles.notice}>نتیجه ثبت تأیید نشد. ابتدا وضعیت درخواست را بررسی کنید و در صورت نیاز دوباره تلاش کنید.</p>:null}
  <div className={styles.tableWrap}><table className={styles.table}><thead><tr><th>ماه قرارداد</th><th>دریافت‌کننده</th><th>سررسید</th><th>مبلغ تعهد</th>{schedule.items.some(r=>r.bankSharePending||r.bankShare)&&<><th>سهم چارخونه</th><th>خالص واریز بانک</th></>}<th>مبلغ پرداخت تأییدشده</th><th>وضعیت</th><th>اقدام</th></tr></thead>
  <tbody>{schedule.items.map(row=><tr key={row.contractMonthNumber+"-"+row.purpose}>
   <th scope="row">ماه {row.contractMonthNumber.toLocaleString("fa-IR")}</th><td>{row.purpose==="OwnerPayout"?"مالک":"بانک"}</td>
   <td>{formatDate(row.dueAtUtc)}</td><td><bdi>{displayMoneyRial(row.bankShare?.grossRial??row.amountRial)}</bdi></td>
   {schedule.items.some(r=>r.bankSharePending||r.bankShare)&&<><td>{row.bankShare?<><bdi>{displayMoneyRial(row.bankShare.shareRial)}</bdi><small>{Number(row.bankShare.ratePercent).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</small></>:row.bankSharePending?"در دسترس نیست":"—"}</td><td>{row.bankShare?<bdi>{displayMoneyRial(row.bankShare.netRial)}</bdi>:"—"}</td></>}
   <td>{row.confirmedAtUtc?<><bdi>{displayMoneyRial(row.paidRial)}</bdi><small>{formatDate(row.confirmedAtUtc)}</small></>:"—"}</td>
   <td><span className={row.confirmedAtUtc?styles.positive:styles.status}>{payoutStatus(row)}</span></td>
   <td>{canSubmit&&row.canRequest?<form className={styles.form} action={requestPath} method="post">
    <input type="hidden" name="contractId" value={schedule.scopeId}/><input type="hidden" name="month" value={row.contractMonthNumber}/><input type="hidden" name="purpose" value={row.purpose}/>
    <label className={styles.confirm}><input type="checkbox" name="confirm" required value="yes"/> ماه، مبلغ و دریافت‌کننده را تأیید می‌کنم.</label>
    <button className={styles.primary} type="submit">ثبت درخواست واریز</button>
    </form>:row.canRequest?"ثبت درخواست در دسترس نیست":"—"}</td>
  </tr>)}</tbody></table></div>
 </section>;
}
