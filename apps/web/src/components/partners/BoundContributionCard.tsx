import {boundContributionStatus,type BoundContribution} from "@/lib/boundContributionData";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";
import styles from "./structuredCollectionSchedule.module.css";
export function BoundContributionCard({entry,applicationId,placement,requestPath,canSubmit,result}:{entry:BoundContribution;applicationId?:string;placement:boolean;requestPath:string;canSubmit:boolean;result?:string|string[]}){
 const title=placement?"واریز آورده به کارگزاری":"پرداخت آورده مستأجر";
 return <section className={styles.card} dir="rtl" aria-label={title}>
  <h2>{title}</h2><p>{placement?"مبلغ دریافتی تأییدشده برای واریز به کارگزاری مشخص‌شده در طرح":"مبلغ آورده تعیین‌شده در پرونده تأمین مالی"}</p>
  <p>مبلغ: <strong><bdi>{displayMoneyRial(entry.amountRial)}</bdi></strong></p>
  <p>قرارداد <bdi>{entry.contractId.slice(0,8)}</bdi> — <span className={entry.state==="PaymentConfirmed"?styles.positive:styles.status}>{boundContributionStatus(entry.state)}</span></p>
  <p className={styles.note}>ثبت درخواست به معنی واریز وجه یا تأیید پرداخت نیست.</p>
  {result==="recorded"&&entry.requestId?<p role="status" className={styles.notice}>{entry.state==="PaymentConfirmed"?"پرداخت در سوابق مالی تأیید شده است.":"درخواست پرداخت ثبت شده است و هنوز پرداخت تأیید نشده است."}</p>:
  result==="unconfirmed"?<p role="alert" className={styles.notice}>نتیجه ثبت تأیید نشد. ابتدا وضعیت درخواست را بررسی کنید.</p>:null}
  {canSubmit&&entry.state==="ReadyToRequest"?<form className={styles.form} action={requestPath} method="post">
   {!placement&&applicationId&&<input type="hidden" name="applicationId" value={applicationId}/>}
   <input type="hidden" name="contractId" value={entry.contractId}/><input type="hidden" name="allocationId" value={entry.allocationId}/>
   <label className={styles.confirm}><input type="checkbox" name="confirm" required value="yes"/> مبلغ و قرارداد را تأیید می‌کنم.</label>
   <button className={styles.primary} type="submit">{placement?"ثبت درخواست واریز به کارگزاری":"ثبت درخواست پرداخت آورده"}</button>
  </form>:entry.state==="ReadyToRequest"?<p>ثبت درخواست در دسترس نیست.</p>:null}
 </section>;
}
