import {readFundingEvidence} from "@/lib/bankFundingEvidence";
import {BankPortalFrame} from "../../BankPortalFrame";
import {notFound} from "next/navigation";
import {bankReadContext} from "../../bankReadContext";
import {parseReviewPage,parseReviewReceipt,reviewId,reviewRequest,manualReviewUiReady,reviewDisplay,reviewTomanDisplay,safeBankManagerName,bankFundingPaymentCandidate} from "@/lib/bankManualReview";
import {requestBankReadPage} from "@/lib/bankReadSummary";
import Link from "next/link";
import shell from "@/app/bank/panel.module.css";
import styles from "../[section]/bank-read.module.css";
import reviewStyles from "./review.module.css";
export const dynamic="force-dynamic";
export default async function BankReviewPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string;receipt?:string}>}){
 const {kind,id}=await params;const query=await searchParams;
 if(!manualReviewUiReady()||kind!=="bank"||!reviewId(id)||process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED!=="true"||process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED!=="true")notFound();
 const page=Number(query.page??"1");if(!Number.isSafeInteger(page)||page<1||page>10000)notFound();
 const context=await bankReadContext();
 const response=await reviewRequest(context,id,"?page="+page+"&pageSize=20","GET");
 if(!response?.ok)notFound();
 const data=parseReviewPage(await response.json().catch(()=>null),page);if(!data)notFound();
 const receiptResponse=reviewId(query.receipt)?await reviewRequest(context,id,"/"+query.receipt+"/decision","GET"):null;
 const receipt=receiptResponse?.ok?parseReviewReceipt(await receiptResponse.json().catch(()=>null)):null;
 const candidate=receipt?.decision==="Approved"&&reviewId(query.receipt)?await bankFundingPaymentCandidate(context,id,query.receipt):null;
 const payment=candidate&&candidate.amountRial===receipt?.approvedLoanRial?candidate:null;
 const identity=await requestBankReadPage(context,id,1);if(!identity)notFound();
 const managerName=safeBankManagerName(context.authorization);
 const root="/partner/bank/"+id;

 const digits=new Intl.NumberFormat("fa-IR");
 const funding=await readFundingEvidence(id,1,1);
 return <BankPortalFrame id={id} bankName={identity.bankName} managerName={managerName} section="requests" allowLogout={context.allowInternalApiHttp} funding={!!funding}>
    <header className={shell.header+" "+styles.productHeader}><div className={shell.headerCopy}><p className={styles.breadcrumb}>پنل بانک / بررسی درخواست‌ها</p><h1>بررسی درخواست‌های بانک</h1><p>ثبت تصمیم معتبر بانک</p></div></header>
 <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>درخواست‌های آماده بررسی</h2><Link className={styles.viewAll} href={root+"/requests"}>همه درخواست‌ها <span dir="ltr" aria-hidden="true">‹</span></Link></div>
 {receipt&&<div role="status"><p>تصمیم بانک: {receipt.decision==="Approved"?"تأیید":"رد"}</p><p>مرجع ثبت‌شده: <bdi>{receipt.bankReference}</bdi></p>{receipt.approvedLoanRial&&<p>مبلغ مصوب: {reviewTomanDisplay(receipt.approvedLoanRial)}</p>}<p>ثبت تصمیم؛ نه تأیید پرداخت.</p></div>}
 {payment&&<section className={reviewStyles.item} aria-label="درخواست تأمین مالی">
  <h3>درخواست پرداخت به کارگزاری</h3><dl className={reviewStyles.facts}><div><dt>کارگزاری</dt><dd>{reviewDisplay(payment.brokerageName)}</dd></div><div><dt>مبلغ مصوب</dt><dd>{reviewTomanDisplay(payment.amountRial)}</dd></div><div><dt>وضعیت</dt><dd>{payment.state==="PaymentRequested"?"درخواست ثبت شده؛ در انتظار اجرای معتبر":"آماده ثبت درخواست پرداخت"}</dd></div></dl>
  {payment.state==="ReadyToRequest"&&<form method="post" action={root+"/review/funding-payment-request"} className={reviewStyles.form}>
   <input type="hidden" name="approvalId" value={payment.approvalId}/>
   <label><input type="checkbox" name="confirmation" value="confirmed" required/>تأیید می‌کنم مبلغ مصوب برای همین کارگزاری درخواست شود.</label>
   <button type="submit" className={reviewStyles.approve}>ثبت درخواست پرداخت</button>
  </form>}
  {payment.state==="PaymentRequested"&&<p role="status">هنوز پرداخت تأیید نشده است.</p>}
 </section>}
 <p className={styles.smallNote}>تصمیم بانک فقط برای درخواست دارای رضایت معتبر و نسخه مشخص طرح ثبت می‌شود. ثبت تصمیم به معنی پرداخت یا تأمین مالی نیست.</p>
 {!data.items.length&&<div className={styles.emptyState} role="status"><span className={styles.emptyIcon} aria-hidden="true"><img src="/brand/bank-preview-requests.svg" alt=""/></span><strong>در این صفحه درخواستی برای بررسی در دسترس نیست.</strong></div>}
 {data.items.map(item=><article key={item.approvalId} className={reviewStyles.item}>
 <div className={reviewStyles.itemHeading}><h3>{reviewDisplay(item.planTitle)}</h3><span className={styles.statusChip+" "+(item.decisionRecorded?styles.approved:styles.waiting)}>{item.decisionRecorded?"تصمیم ثبت شده":"در انتظار بررسی"}</span></div><dl className={reviewStyles.facts}><div><dt>زمان ثبت</dt><dd>{new Date(item.createdAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran"})}</dd></div>
 <div><dt>مرجع معتبر درخواست</dt><dd><bdi>{item.bankReference}</bdi></dd></div><div><dt>رتبه اعتباری</dt><dd><bdi>{reviewDisplay(item.grade)}</bdi></dd></div>
 <div><dt>حداکثر مبلغ واجد شرایط</dt><dd>{reviewTomanDisplay(item.maximumEligibleLoanRial)}</dd></div></dl>
 {item.decisionRecorded?<p>تصمیم ثبت شده؛ در انتظار بررسی سامانه</p>:<details className={reviewStyles.details}><summary>بررسی و ثبت تصمیم <span dir="ltr" aria-hidden="true">‹</span></summary><div className={reviewStyles.forms}>
 {(["Approved","Declined"] as const).map(decision=><form key={decision} method="post" action={root+"/review/decision"} className={reviewStyles.form}>
 <h3>{decision==="Approved"?"تأیید درخواست":"رد درخواست"}</h3>
 <input type="hidden" name="approvalId" value={item.approvalId}/><input type="hidden" name="revision" value={item.revision}/>
 <input type="hidden" name="decision" value={decision}/>
 {decision==="Approved"&&<label className={reviewStyles.label}>مبلغ مصوب (تومان)<input required name="approvedLoanToman" inputMode="numeric" maxLength={20} className={reviewStyles.input}/></label>}
 <input type="hidden" name="decisionReference" value={item.bankReference}/><p>مرجع این درخواست: <bdi>{item.bankReference}</bdi> · اعتبار تا {new Date(item.expiresAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran"})}</p>
 <p>اطلاعات هویتی و شماره حساب را وارد نکنید.</p>
 <label><input required name="confirmation" value="confirmed" type="checkbox"/> مسئولیت صحت این تصمیم را تأیید می‌کنم.</label>
 <button type="submit" className={decision==="Approved"?reviewStyles.approve:reviewStyles.decline}>ثبت {decision==="Approved"?"تأیید":"رد"}</button>
 </form>)}</div></details>}
 </article>)}
 <nav className={styles.pagination} aria-label="صفحات">{page>1&&<Link href={root+"/review?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {digits.format(page)}</span>{data.hasMore&&page<10000&&<Link href={root+"/review?page="+(page+1)}>صفحه بعد <span dir="ltr">‹</span></Link>}</nav>
 </section>
 </BankPortalFrame>;
}
