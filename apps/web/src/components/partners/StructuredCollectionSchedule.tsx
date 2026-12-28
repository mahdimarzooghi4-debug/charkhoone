import {structuredCollectionStatus,structuredMonth,type StructuredCollectionSchedule} from "@/lib/structuredCollectionData";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";
import styles from "./structuredCollectionSchedule.module.css";
type Query={collectionMonth?:string|string[];collectionResult?:string|string[]};
const formatDate=(date:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(date));
export function StructuredCollectionScheduleCard({schedule,scope,requestPath,canSubmit,query={}}:{
  schedule:StructuredCollectionSchedule;scope:"tenant"|"organization";requestPath:string;canSubmit:boolean;query?:Query;
}){
 const selected=structuredMonth(query.collectionMonth),reported=schedule.items.find(i=>i.contractMonthNumber===selected);
 return <section className={styles.card} dir="rtl" aria-label="برنامه پرداخت ماهانه">
   <h2>برنامه پرداخت ماهانه {scope==="tenant"?"سهم مستأجر":"سهم سازمان"}</h2>
   <p className={styles.note}>مبلغ هر ماه طبق شرایط ثبت‌شده همین قرارداد است. نیازی به ورود مبلغ نیست. ثبت درخواست به معنی واریز یا تأیید پرداخت نیست.</p>
   {query.collectionResult==="recorded"&&reported?.requestId?<p role="status" className={styles.notice}>{reported.confirmedAtUtc?"پرداخت این ماه در سوابق مالی تأیید شده است.":"درخواست پرداخت این ماه ثبت شده است و هنوز پرداخت انجام یا تأیید نشده است."}</p>:
    query.collectionResult==="unconfirmed"?<p role="alert" className={styles.notice}>نتیجه ثبت تأیید نشد. ابتدا وضعیت همین ماه را بررسی کنید و در صورت نیاز دوباره تلاش کنید.</p>:null}
   <div className={styles.tableWrap}><table className={styles.table}><thead><tr><th>ماه قرارداد</th><th>سررسید</th><th>مبلغ سهم شما</th><th>مبلغ پرداخت تأییدشده</th><th>وضعیت</th><th>اقدام</th></tr></thead>
   <tbody>{schedule.items.map(row=><tr key={row.contractMonthNumber}>
     <th scope="row">ماه {row.contractMonthNumber.toLocaleString("fa-IR")}</th>
     <td>{formatDate(row.dueAtUtc)}</td><td><bdi>{displayMoneyRial(row.amountRial)}</bdi></td>
     <td>{row.confirmedAtUtc?<><bdi>{displayMoneyRial(row.paidRial)}</bdi><small>{formatDate(row.confirmedAtUtc)}</small></>:"—"}</td>
     <td><span className={row.confirmedAtUtc?styles.positive:styles.status}>{structuredCollectionStatus(row)}</span></td>
     <td>{canSubmit&&row.canRequest?<form className={styles.form} action={requestPath} method="post">
       {scope==="tenant"&&<input type="hidden" name="contractId" value={schedule.scopeId}/>}
       <input type="hidden" name="month" value={row.contractMonthNumber}/>
       <label className={styles.confirm}><input type="checkbox" name="confirm" required value="yes"/> مبلغ و ماه را تأیید می‌کنم.</label>
       <button className={styles.primary} type="submit">ثبت درخواست پرداخت</button>
     </form>:row.canRequest?"ثبت درخواست در دسترس نیست":"—"}</td>
   </tr>)}</tbody></table></div>
 </section>;
}
