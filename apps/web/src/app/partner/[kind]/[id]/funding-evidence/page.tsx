import Link from "next/link";
import { notFound } from "next/navigation";
import { randomUUID } from "node:crypto";
import PersianDateField from "@/components/admin/PersianDateField";
import { readFundingEvidence, validId, evidencePage, safeEvidenceName, evidenceManagerName } from "@/lib/bankFundingEvidence";
import { bankIdentityName, bankHumanName } from "@/lib/bankDisplay";
import { bankReadContext } from "../../bankReadContext";
import shell from "@/app/bank/panel.module.css";
import styles from "../[section]/bank-read.module.css";
import own from "./funding-evidence.module.css";

export const dynamic="force-dynamic";
const n=(s:string)=>BigInt(s).toLocaleString("fa-IR");
const d=(s:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(s));
const sections=[["summary","خانه","home"],["requests","درخواست‌ها","requests"],["plans","طرح‌ها","plans"],["receive-pay","دریافت و پرداخت","payments"],["settings","تنظیمات","settings"]] as const;
export default async function FundingEvidence({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{targetPage?:string;historyPage?:string;result?:string;retry?:string}>}){
 const {kind,id}=await params;
 if(kind!=="bank"||!validId(id))notFound();
 const q=await searchParams,tp=evidencePage(q.targetPage),hp=evidencePage(q.historyPage);
 const data=await readFundingEvidence(id,tp,hp);
 if(!data)notFound();
 const ctx=await bankReadContext(),manager=bankHumanName(evidenceManagerName(ctx.authorization)),bankName=bankIdentityName(safeEvidenceName(data.bankName)??"بانک");
 const prefix="/partner/bank/"+id, base=prefix+"/funding-evidence";
 const recorded=q.result==="recorded"&&validId(q.retry)&&data.items.some(e=>e.id===q.retry);
 const retry=(q.result==="unconfirmed"||q.result==="invalid")&&validId(q.retry)?q.retry:null;
 return <main className={shell.page+" "+styles.productPanel} dir="rtl">
  <section className={shell.mainContent+" "+styles.productMain}>
   <header className={shell.header+" "+styles.productHeader}>
    <div className={shell.userInfo}><div className={shell.userCopy}><strong>{manager??bankName}</strong><span>مدیر بانک</span></div></div>
    <div className={shell.headerCopy}><p className={styles.breadcrumb}>پنل بانک / دریافت و پرداخت</p><h1>مستند تأمین سهم بانک</h1><p>ثبت رسید انتقال خارج از سامانه، در انتظار تطبیق مالی</p></div>
   </header>
   <Link href={prefix+"/receive-pay"} className={styles.primaryLink}>بازگشت به دریافت و پرداخت <span dir="ltr" aria-hidden="true">‹</span></Link>
   <section className={styles.surface}><h2 className={shell.sectionTitle}>ثبت رسید بانکی</h2>
    <div className={own.notice}><strong>ثبت انتقال خارج از سامانه</strong><p>برای سهم مصوب بانک پس از شروع درخواست مسدودی اصل سرمایه، رسید واقعی را ثبت کنید. ثبت رسید به معنی تأیید وصول وجه، مسدودی سرمایه، پرداخت یا ثبت سند مالی نیست. مقصد انتقال باید از مجرای رسمی صندوق تأیید شود.</p></div>
    {recorded&&<p role="status" className={own.message}>رسید ثبت شد و در انتظار تطبیق مالی است.</p>}
    {q.result==="invalid"&&<p role="alert" className={own.warning}>اطلاعات یا فایل رسید معتبر نیست. لطفاً اطلاعات دقیق رسید را دوباره بررسی کنید.</p>}
    {q.result==="unconfirmed"&&<p role="alert" className={own.warning}>ثبت جدید تأیید نشد. ابتدا سوابق را بررسی کنید؛ اگر ثبت نشده، همان اطلاعات و همان رسید را دوباره ارسال کنید.</p>}
    {data.targets.length===0?<p className={styles.smallNote}>در این صفحه درخواست تأمین سهم بانک قابل ثبت رسید نیست.</p>:data.targets.map(t=>
     <details key={t.allocationId} className={own.target}>
     <summary className={own.targetSummary}><span><strong>{t.planTitle}</strong><small>مرجع تأیید بانک: <bdi dir="ltr">{t.approvalReference}</bdi></small></span><span className={own.amount}><strong>{n(t.amountRial)} ریال</strong><small>{d(t.requestedAtUtc)}</small></span><span className={own.chevron} dir="ltr" aria-hidden="true">‹</span></summary>
     <form action={base+"/submit"} method="post" encType="multipart/form-data" className={own.form}>
      <input type="hidden" name="id" value={retry??randomUUID()}/><input type="hidden" name="allocationId" value={t.allocationId}/><input type="hidden" name="freezeId" value={t.freezeId}/>
      <p className={own.note}>نسخه طرح: {t.planVersion.replace(/[0-9]/g,x=>String.fromCharCode(0x6f0+Number(x)))} — اطلاعات را مطابق رسید واقعی وارد کنید.</p>
      <div className={own.fields}>
       <label>شماره مرجع بانکی<input required name="bankReference" dir="ltr" maxLength={120}/></label>
       <label>مبلغ واقعی رسید (ریال)<input required name="amountRial" dir="ltr" inputMode="numeric" maxLength={20}/></label>
       <PersianDateField label="تاریخ و زمان انتقال (شمسی، وقت تهران)" name="paidAtLocal" required withTime/>
       <label>روش انتقال<select name="method" required><option value="transfer">انتقال بانکی</option><option value="paya">پایا</option><option value="satna">ساتنا</option></select></label>
       <label>فایل رسید (PDF، PNG یا JPEG؛ تا ۲ مگابایت)<input name="receipt" type="file" accept=".pdf,.png,.jpg,.jpeg" required/></label>
       <label>توضیحات رسید<textarea name="reason" maxLength={1000} required rows={3}/></label>
      </div>
      <button className={own.button} type="submit">ثبت مستند برای تطبیق</button>
     </form></details>)}
    <nav className={styles.pagination} aria-label="صفحات درخواست تأمین">
     {tp>1&&<Link href={base+"?targetPage="+(tp-1)+"&historyPage="+hp}>صفحه قبل</Link>}
     <span>صفحه {tp.toLocaleString("fa-IR")}</span>{data.targetsHasMore&&tp<10000&&<Link href={base+"?targetPage="+(tp+1)+"&historyPage="+hp}>صفحه بعد ‹</Link>}
    </nav>
   </section>
   <section className={styles.surface}><h2 className={shell.sectionTitle}>سوابق مستندات</h2>
    {data.items.length===0?<p className={styles.smallNote}>در این صفحه رسید ثبت نشده است.</p>:<div className={shell.tableWrap}><table className={styles.table}><thead><tr><th>شماره مرجع بانکی</th><th>مبلغ رسید (ریال)</th><th>زمان انتقال</th><th>زمان ثبت</th><th>وضعیت</th></tr></thead>
      <tbody>{data.items.map(e=><tr key={e.id}><td><bdi dir="ltr">{e.bankReference}</bdi></td><td>{n(e.amountRial)}</td><td>{d(e.paidAtUtc)}</td><td>{d(e.createdAtUtc)}</td><td><span className={styles.statusChip+" "+styles.waiting}>در انتظار تطبیق مالی</span></td></tr>)}</tbody></table></div>}
    <nav className={styles.pagination} aria-label="صفحات سوابق رسید">
     {hp>1&&<Link href={base+"?targetPage="+tp+"&historyPage="+(hp-1)}>صفحه قبل</Link>}
     <span>صفحه {hp.toLocaleString("fa-IR")}</span>{data.historyHasMore&&hp<10000&&<Link href={base+"?targetPage="+tp+"&historyPage="+(hp+1)}>صفحه بعد ‹</Link>}
    </nav>
   </section>
   <section className={styles.surface}><div className={own.integrationHeader}><h2 className={shell.sectionTitle}>اتصال سامانه بانک و صندوق</h2><span className={styles.statusChip+" "+styles.waiting}>تأیید نشده</span></div><p className={own.note}>اتصال عملیاتی پرداخت برای این بانک در این صفحه تأیید نشده است. برای راه‌اندازی، مشخصات رسمی API، هویت و مقصد صندوق، نحوه اعتبارسنجی پاسخ و تطبیق بانکی باید توسط مسئولان مجاز تأیید شود. این پنل هیچ پرداخت آزمایشی یا خودکار انجام نمی‌دهد.</p></section>
  </section>
  <aside className={shell.sidebar+" "+styles.productSidebar}><div className={shell.brand+" "+styles.productBrand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/>
   <div className={shell.bankIdentity+" "+styles.productIdentity}><strong>{bankName}</strong>{manager&&<span className={styles.managerName}>{manager}</span>}<span>مدیر بانک</span></div></div>
   <nav className={shell.nav} aria-label="منوی بانک">{sections.map(([key,label,icon])=><Link className={shell.navItem+(key==="receive-pay"?" "+shell.navActive:"")} href={prefix+"/"+key} key={key} data-bank-nav={key} aria-current={key==="receive-pay"?"page":undefined}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></Link>)}
    <a className={shell.navItem+" "+shell.logout} href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank"><span>خروج از حساب</span><img src="/brand/bank-preview-logout.svg" alt=""/></a>
   </nav>
  </aside>
 </main>;
}
