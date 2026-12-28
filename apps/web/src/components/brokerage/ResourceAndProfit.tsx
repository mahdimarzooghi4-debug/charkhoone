import Link from "next/link";
import { randomUUID } from "node:crypto";
import { brokerageId } from "@/lib/brokeragePortalData";
import { documentaryDate } from "@/lib/brokerageDocumentaryData";
import type { MonthlyProfit,MonthlyProfitPage,ResourcesPage } from "@/lib/brokerageProfitData";
import styles from "./resourceProfit.module.css";
import {displayMoneyRial} from "@/lib/partnerMoneyDisplay";

const shortReference=(value:string)=>"…"+value.slice(-8).toUpperCase();
const number=displayMoneyRial;
const date=(n:string)=>documentaryDate(n);
const months=["فروردین","اردیبهشت","خرداد","تیر","مرداد","شهریور","مهر","آبان","آذر","دی","بهمن","اسفند"];
const percent=(n:string)=>n.replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)]).replace(".","٫")+"٪";
const period=(y:number,m:number)=>months[m-1]+" "+y.toLocaleString("fa-IR",{useGrouping:false});
type Query={result?:string|string[];requestId?:string|string[];reportId?:string|string[]};

function Metric({label,amount}:{label:string;amount:string}){
  return <article className={styles.metric}><span>{label}</span><strong><bdi>{number(amount)}</bdi></strong></article>;
}
function Pager({page,hasMore,href,label}:{page:number;hasMore:boolean;href:(n:number)=>string;label:string}){
  return <nav aria-label={label} className={styles.pager}>
    {page>1&&<Link href={href(page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>
    {hasMore&&page<10000&&<Link href={href(page+1)}>صفحه بعد ‹</Link>}
  </nav>;
}
export function ResourceOverview({data,href,exportHref}:{data:ResourcesPage|null;href:(n:number)=>string;exportHref?:string}){
  return <section className={styles.section} aria-labelledby="brokerage-resource-heading" dir="rtl">
    <div className={styles.heading}><h2 id="brokerage-resource-heading">گردش منابع</h2>{data&&exportHref&&<a className={styles.export} href={exportHref}>خروجی اکسل</a>}</div>
    <p>ورود و خروج تأییدشده برای این کارگزاری، با تفکیک منشأ وجه و پرونده.</p>
    {!data?<p role="status" className={styles.empty}>اطلاعات گردش منابع در دسترس نیست.</p>:
      !data.hasConfirmedResources?<p role="status" className={styles.empty}>هنوز گردش تأییدشده‌ای ثبت نشده است.</p>:<>
      <div className={styles.metrics}>
        <Metric label="دریافت از بانک" amount={data.bankInRial}/>
        <Metric label="دریافت از چارخونه" amount={data.settlementInRial}/>
        <Metric label="بازگشت ثبت‌شده به چارخونه" amount={data.recordedReturnRial}/>
        <Metric label="خالص ورود و خروج ثبت‌شده" amount={data.netRecordedRial}/>
      </div>
      <p className={styles.note}>خالص گردش ثبت‌شده، مانده واقعی حساب بانکی یا مبلغ قابل برداشت نیست. واریز سود ماهانه جداگانه نمایش داده می‌شود.</p>
      <div className={styles.tableWrap}><table className={styles.table} aria-label="ریز گردش تأییدشده منابع"><thead><tr><th>نوع گردش</th><th>شناسه پرونده</th><th>شناسه قرارداد</th><th>مبلغ</th><th>زمان تأیید</th></tr></thead>
      <tbody>{data.items.map(item=><tr key={item.instructionId}>
        <td>{item.purpose==="BankFunding"?"دریافت از بانک":item.purpose==="BrokeragePlacement"?"دریافت از چارخونه":"بازگشت به چارخونه"}</td>
        <td><bdi className={styles.identifier}>{shortReference(item.caseId)}</bdi></td><td><bdi className={styles.identifier}>{shortReference(item.contractId)}</bdi></td>
        <td><bdi>{number(item.amountRial)}</bdi></td><td>{date(item.confirmedAtUtc)}</td></tr>)}
        {!data.items.length&&<tr><td colSpan={5}>گردشی در این صفحه نیست.</td></tr>}</tbody></table></div>
      <Pager page={data.page} hasMore={data.hasMore} href={href} label="صفحات گردش منابع"/>
      </>}
  </section>;
}
function paymentStatus(item:MonthlyProfit){
  if(BigInt(item.profitRial)<=0n)return "پرداخت ندارد";
  if(BigInt(item.paidRial)===BigInt(item.profitRial))return "پرداخت تأییدشده";
  if(item.paymentRequested)return "در انتظار تأیید پرداخت";
  return "درخواست پرداخت ثبت نشده";
}
function PaymentRequest({id,item}:{id:string;item:MonthlyProfit}){
  if(item.paymentRequested||BigInt(item.profitRial)<=0n)return null;
  return <form className={styles.paymentForm} action={"/partner/brokerage/"+id+"/profit-submit"} method="post">
    <input type="hidden" name="action" value="payment"/><input type="hidden" name="reportId" value={item.id}/>
    <label className={styles.confirm}><input type="checkbox" name="confirm" required value="yes"/> درخواست واریز سود این ماه به چارخونه را تأیید می‌کنم.</label>
    <button className={styles.button} type="submit">درخواست پرداخت سود</button>
  </form>;
}
export function MonthlyProfitOverview({id,data,canSubmitReport=false,canRequestPayment=false,canReport=false,query={},href,exportHref}:{id:string;data:MonthlyProfitPage|null;canSubmitReport?:boolean;canRequestPayment?:boolean;canReport?:boolean;query?:Query;href:(n:number)=>string;exportHref?:string}){
  const reported=brokerageId(query.reportId)?data?.items.find(i=>i.id===query.reportId):null;
  const requestId=brokerageId(query.requestId)?query.requestId:randomUUID();
  return <section className={styles.section} aria-labelledby="brokerage-profit-heading" dir="rtl">
    <div className={styles.heading}><h2 id="brokerage-profit-heading">عملکرد واقعی ماهانه</h2>{data&&exportHref&&<a className={styles.export} href={exportHref}>خروجی اکسل</a>}</div>
    <p>سود یا زیان محقق‌شده کل منابع چارخونه در هر ماه شمسی؛ جدا از مبلغی که واقعاً واریز شده است.</p>
    {!data?<p role="status" className={styles.empty}>اطلاعات عملکرد ماهانه در دسترس نیست.</p>:<>
      {(canSubmitReport||canRequestPayment)&&query.result==="error"?<p role="alert" className={styles.notice}>عملیات تأیید نشد. اگر قبلاً درخواست ثبت شده است، ابتدا وضعیت سوابق را بررسی کنید. سپس در صورت نیاز دوباره تلاش کنید.</p>:
      (canSubmitReport||canRequestPayment)&&query.result==="submitted"?<p role="status" className={styles.notice}>{reported?reported.paymentRequested?(BigInt(reported.paidRial)===BigInt(reported.profitRial)?"واریز سود در گردش مالی تأیید شده است.":"درخواست پرداخت در سوابق ثبت شده است؛ واریز هنوز باید تأیید شود."):"گزارش عملکرد در سوابق ثبت شده است.":"برای بررسی نتیجه، سوابق عملکرد ماهانه را مشاهده کنید."}</p>:null}
      {canSubmitReport&&<details className={styles.reportDisclosure} open={canReport}><summary className={styles.button}>ثبت سود ماهانه</summary><form className={styles.form} action={"/partner/brokerage/"+id+"/profit-submit"} method="post">
        <h3 className={styles.wide}>ثبت عملکرد ماه پایان‌یافته</h3>
        <input type="hidden" name="action" value="report"/><input type="hidden" name="id" value={requestId}/>
        <label>سال شمسی<input name="persianYear" placeholder="۱۴۰۵" inputMode="numeric" maxLength={4} required/></label>
        <label>ماه شمسی<select name="persianMonth" required defaultValue=""><option value="" disabled>انتخاب ماه</option>{months.map((m,i)=><option key={m} value={i+1}>{m}</option>)}</select></label>
        <label>سود یا زیان واقعی (ریال)<input name="profitRial" placeholder="مثلاً ۲۸۰۰۰۰۰۰" required maxLength={21} inputMode="text"/><small>زیان را با علامت منفی وارد کنید. صفر نیز قابل ثبت است.</small></label>
        <label>نرخ بازده اعلام‌شده (درصد، اختیاری)<input name="reportedRatePercent" maxLength={11} inputMode="text" placeholder="مثلاً ۲٫۸"/><small>نرخ واقعی اعلام‌شده؛ نه نرخ برآوردی سامانه.</small></label>
        <label className={styles.confirm+" "+styles.wide}><input type="checkbox" required name="confirm" value="yes"/> تأیید می‌کنم مبلغ مربوط به عملکرد واقعی این کارگزاری در ماه انتخابی است.</label>
        {!canReport&&<p role="status" className={styles.note+" "+styles.wide}>هنوز منابع ورودی تأییدشده‌ای وجود ندارد. پس از ورود منابع، ثبت عملکرد فعال می‌شود.</p>}
        <button className={styles.button+" "+styles.wide} type="submit" disabled={!canReport}>ثبت عملکرد ماهانه</button>
      </form></details>}
      <div className={styles.tableWrap}><table className={styles.table} aria-label="سوابق سود و پرداخت ماهانه">
        <thead><tr><th>دوره</th><th>ورود منابع ثبت‌شده تا پایان ماه</th><th>بازگشت ثبت‌شده تا پایان ماه</th><th>خالص گردش ثبت‌شده</th><th>سود / زیان گزارش‌شده</th><th>بازده اعلام‌شده</th><th>تاریخ ثبت</th><th>سود پرداخت‌شده و تأییدشده</th><th>وضعیت</th>{canRequestPayment&&<th>عملیات</th>}</tr></thead>
        <tbody>{data.items.map(item=><tr key={item.id}>
          <th scope="row">{period(item.persianYear,item.persianMonth)}</th>
          <td><bdi>{number(item.principalInRial)}</bdi></td><td><bdi>{number(item.principalReturnRial)}</bdi></td><td><bdi>{number(item.netRecordedRial)}</bdi></td>
          <td><bdi>{number(item.profitRial)}</bdi></td><td>{item.reportedRatePercent===null?"اعلام نشده":<bdi>{percent(item.reportedRatePercent)}</bdi>}</td>
          <td>{date(item.reportedAtUtc)}</td><td><bdi>{number(item.paidRial)}</bdi></td><td>{paymentStatus(item)}</td>
          {canRequestPayment&&<td><PaymentRequest id={id} item={item}/></td>}
        </tr>)}
        {!data.items.length&&<tr><td colSpan={canRequestPayment?10:9}>هنوز گزارش عملکرد ماهانه‌ای ثبت نشده است.</td></tr>}
      </tbody></table></div>
      <p className={styles.note}>ثبت درخواست پرداخت به معنی واریز وجه نیست؛ مبلغ پرداخت‌شده فقط پس از تأیید گردش مالی نمایش داده می‌شود.</p>
      <Pager page={data.page} hasMore={data.hasMore} href={href} label="صفحات عملکرد ماهانه"/>
    </>}
  </section>;
}
