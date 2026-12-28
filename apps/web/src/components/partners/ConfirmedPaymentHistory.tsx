import Link from "next/link";
import {confirmedPaymentPurposeLabels,confirmedPartyLabels,type ConfirmedPaymentPage,type ConfirmedPaymentScope} from "@/lib/confirmedPaymentData";
import styles from "./confirmedPaymentHistory.module.css";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";

const shortReference=(value:string)=>"…"+value.slice(-8).toUpperCase();
export function ConfirmedPaymentHistory({data,scope,href,exportHref}:{data:ConfirmedPaymentPage|null;scope:ConfirmedPaymentScope;href:(n:number)=>string;exportHref?:string}){
  return <section className={styles.card} dir="rtl" aria-label="پرداخت‌های تأییدشده">
    <div className={styles.heading}><h2>پرداخت‌های تأییدشده</h2>{data&&exportHref&&<a href={exportHref} className={styles.export}>خروجی اکسل</a>}</div>
    <p className={styles.note}>تنها گردش‌هایی که تأیید مالی شده‌اند در این فهرست نمایش داده می‌شوند. رسیدهای ثبت‌شده در انتظار بررسی، جداگانه هستند.</p>
    {!data?<p className={styles.empty} role="status">سوابق پرداخت تأییدشده در دسترس نیست.</p>:
      !data.items.length?<p className={styles.empty} role="status">{data.page===1?"هنوز پرداخت تأییدشده‌ای ثبت نشده است.":"در این صفحه پرداخت تأییدشده‌ای نیست."}</p>:
      <div className={styles.tableWrap}><table className={styles.table}><thead><tr><th>شناسه پرداخت</th><th>{scope==="organization"?"مرجع رضایت پرونده":"مرجع پرونده"}</th>{scope!=="organization"&&<th>شناسه قرارداد</th>}<th>نوع پرداخت</th><th>مسیر انتقال</th><th>مبلغ</th><th>زمان تأیید</th><th>وضعیت</th></tr></thead>
      <tbody>{data.items.map(item=><tr key={item.id}>
        <td><bdi className={styles.identifier}>{shortReference(item.id)}</bdi></td><td>{item.caseReference?<bdi className={styles.identifier}>{shortReference(item.caseReference)}</bdi>:"—"}</td>
        {scope!=="organization"&&<td>{item.contractId?<bdi className={styles.identifier}>{shortReference(item.contractId)}</bdi>:"—"}</td>}
        <td>{confirmedPaymentPurposeLabels[item.purpose]}</td><td>{confirmedPartyLabels[item.sourceKind]} به {confirmedPartyLabels[item.destinationKind]}</td>
        <td><bdi>{displayMoneyRial(item.amountRial)}</bdi></td>
        <td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(item.confirmedAtUtc))}</td>
        <td><span className={styles.confirmed}>تأییدشده</span></td>
      </tr>)}</tbody></table></div>}
    {data&&<nav aria-label="صفحات پرداخت‌های تأییدشده" className={styles.pager}>
      {data.page>1&&<Link href={href(data.page-1)}>صفحه قبل</Link>}<span>صفحه {data.page.toLocaleString("fa-IR")}</span>
      {data.hasMore&&data.page<10000&&<Link href={href(data.page+1)}>صفحه بعد ‹</Link>}
    </nav>}
  </section>;
}
