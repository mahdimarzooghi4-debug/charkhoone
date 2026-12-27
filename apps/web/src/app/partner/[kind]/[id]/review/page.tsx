import {notFound} from "next/navigation";
import {bankReadContext} from "../../bankReadContext";
import {parseReviewPage,parseReviewReceipt,reviewId,reviewRequest,manualReviewUiReady,reviewDisplay,reviewTomanDisplay,safeBankManagerName} from "@/lib/bankManualReview";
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
 const identity=await requestBankReadPage(context,id,1);if(!identity)notFound();
 const managerName=safeBankManagerName(context.authorization);
 const root="/partner/bank/"+id;
 const nav=[["summary","خانه","home"],["requests","درخواست‌ها","requests"],["plans","طرح‌ها","plans"],["receive-pay","دریافت و پرداخت","payments"],["settings","تنظیمات","settings"]] as const;
 const digits=new Intl.NumberFormat("fa-IR");
 return <main dir="rtl" className={shell.page+" "+styles.productPanel}>
 <section className={shell.mainContent+" "+styles.productMain}>
 <header className={shell.header+" "+styles.productHeader}><div className={shell.userInfo}><div className={shell.userCopy}><strong>{managerName??reviewDisplay(identity.bankName)}</strong><span>مدیر بانک</span></div></div><div className={shell.headerCopy}><p className={styles.breadcrumb}>پنل بانک / بررسی درخواست‌ها</p><h1>بررسی درخواست‌های بانک</h1><p>ثبت تصمیم معتبر بانک</p></div></header>
 <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>درخواست‌های آماده بررسی</h2><Link className={styles.viewAll} href={root+"/requests"}>همه درخواست‌ها <span dir="ltr" aria-hidden="true">‹</span></Link></div>
 {receipt&&<div role="status"><p>تصمیم بانک: {receipt.decision==="Approved"?"تأیید":"رد"}</p><p>مرجع ثبت‌شده: <bdi>{receipt.bankReference}</bdi></p>{receipt.approvedLoanRial&&<p>مبلغ مصوب: {reviewTomanDisplay(receipt.approvedLoanRial)}</p>}<p>ثبت تصمیم؛ نه تأیید پرداخت.</p></div>}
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
 </section></section>
 <aside className={shell.sidebar+" "+styles.productSidebar}><div className={shell.brand+" "+styles.productBrand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/>
 <div className={shell.bankIdentity+" "+styles.productIdentity}><strong>{reviewDisplay(identity.bankName)}</strong>{managerName&&<span className={styles.managerName}>{managerName}</span>}<span>مدیر بانک</span></div></div>
 <nav className={shell.nav} aria-label="منوی بانک">{nav.map(([key,label,icon])=><Link key={key} href={root+"/"+key} data-bank-nav={key} aria-current={key==="requests"?"page":undefined} className={shell.navItem+(key==="requests"?" "+shell.navActive:"")}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></Link>)}<a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank" className={shell.navItem+" "+shell.logout}><span>خروج از حساب</span><img src="/brand/bank-preview-logout.svg" alt=""/></a></nav>
 </aside></main>;
}
