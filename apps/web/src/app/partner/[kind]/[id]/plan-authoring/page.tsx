import {randomUUID} from "node:crypto";
import Link from "next/link";
import {notFound} from "next/navigation";
import {bankReadContext} from "../../bankReadContext";
import {bankManagerDisplayName} from "@/lib/bankReadSummary";
import {bankPlanAuthoringWebEnabled,isBankPlanId,readBankPlanAuthoring,type BankPlanSource} from "@/lib/bankPlanAuthoring";
import shell from "@/app/bank/panel.module.css";
import styles from "./page.module.css";

export const dynamic="force-dynamic";
export default async function BankPlanAuthoringPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string;result?:string}>}){
  const {kind,id}=await params;
  if(kind!=="bank"||!isBankPlanId(id)||!bankPlanAuthoringWebEnabled())notFound();
  const q=await searchParams;
  const page=q.page===undefined?1:Number(q.page);
  if(!Number.isSafeInteger(page)||page<1||page>10000)notFound();
  const context=await bankReadContext();
  const data=await readBankPlanAuthoring(context,id,page);
  if(!data)notFound();
  const managerName=bankManagerDisplayName(context.authorization);
  const prefix="/partner/bank/"+id, path=prefix+"/plan-authoring";
  const nav=[["summary","خانه","home"],["requests","درخواست‌ها","requests"],["plans","طرح‌ها","plans"],["receive-pay","دریافت و پرداخت","payments"],["settings","تنظیمات","settings"]] as const;
  const fields=(title="",terms="")=><div className={styles.fields}><label>نام طرح<input name="title" defaultValue={title} required maxLength={120}/></label>
    <label>شرایط تسهیلات<textarea name="interestTerms" defaultValue={terms} required maxLength={500} rows={3}/></label></div>;
  const draft=(source?:BankPlanSource)=><form action={path+"/actions"} method="post" className={styles.form}>
    <input type="hidden" name="action" value="create"/><input type="hidden" name="id" value={randomUUID()}/>
    <input type="hidden" name="sourceVersionId" value={source?.id??""}/>
    {fields(source?.title??"",source?.interestTerms??"")}<button className={styles.primary} type="submit">ذخیره پیش‌نویس</button>
  </form>;
  return <main className={shell.page+" "+styles.page} dir="rtl">
    <section className={shell.mainContent+" "+styles.main}>
      <header className={shell.header}><div className={shell.userInfo}><div className={shell.userCopy}><strong>{managerName??data.bankName}</strong><span>مدیر بانک</span></div></div>
        <div className={shell.headerCopy}><h1>مدیریت طرح‌های بانک</h1><p>طرح‌های عمومی تأمین مالی · مدت ثابت {data.termMonths.toLocaleString("fa-IR")} ماه</p></div></header>
      <Link href={prefix+"/plans"} className={styles.back}>← بازگشت به طرح‌ها</Link>
      {q.result==="saved"&&<p className={styles.success} role="status">عملیات با موفقیت ثبت شد.</p>}
      {q.result==="error"&&<p className={styles.error} role="alert">عملیات ثبت نشد. اطلاعات و وضعیت طرح را دوباره بررسی کنید.</p>}
      {!data.canPublish&&<p className={styles.notice}>می‌توانید پیش‌نویس ثبت کنید. انتشار طرح پس از ثبت اتصال معتبر بانک امکان‌پذیر است.</p>}
      <section className={styles.card}><h2>ایجاد طرح عمومی</h2><p className={styles.helper}>شرایط تأمین مالی را وارد کنید. مدت هر طرح ۱۲ ماه است.</p>{draft()}</section>
      <section className={styles.card}><h2>پیش‌نویس‌ها</h2>{data.drafts.length===0?<p className={styles.helper}>پیش‌نویسی در این صفحه ثبت نشده است.</p>:data.drafts.map(item=><article key={item.id} className={styles.item}>
        <h3>{item.title}</h3>
        <form action={path+"/actions"} method="post" className={styles.form}>
          <input type="hidden" name="action" value="edit"/><input type="hidden" name="id" value={item.id}/>
          <input type="hidden" name="expectedTitle" value={item.title}/><input type="hidden" name="expectedTerms" value={item.interestTerms}/>{fields(item.title,item.interestTerms)}
          <button type="submit" className={styles.secondary}>ذخیره تغییرات</button>
        </form>
        {data.canPublish&&<form action={path+"/actions"} method="post" className={styles.publish}>
          <input type="hidden" name="action" value="publish"/><input type="hidden" name="id" value={item.id}/>
          <input type="hidden" name="expectedTitle" value={item.title}/><input type="hidden" name="expectedTerms" value={item.interestTerms}/>
          <label><input type="checkbox" name="confirm" value="true" required/> شرایط ثبت‌شده را برای انتشار تأیید می‌کنم.</label>
          <button className={styles.primary} type="submit">انتشار طرح</button>
        </form>}
      </article>)}</section>
      <section className={styles.card}><h2>طرح‌های منتشرشده</h2><p className={styles.helper}>برای تغییر شرایط، نسخه جدیدی ایجاد کنید. شرایط نسخه قبلی تغییر نمی‌کند.</p>
        {data.publishedPlans.length===0?<p className={styles.helper}>طرح منتشرشده‌ای در این صفحه نیست.</p>:data.publishedPlans.map(source=><details key={source.id} className={styles.item}>
          <summary>{source.title} · ایجاد نسخه جدید</summary>{draft(source)}
        </details>)}
      </section>
      <nav className={styles.pagination} aria-label="صفحه‌ها">{page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>{(data.hasMoreDrafts||data.hasMoreSources)&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد</Link>}</nav>
    </section>
    <aside className={shell.sidebar+" "+styles.sidebar}><div className={shell.brand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/>
      <div className={shell.bankIdentity}><strong>{data.bankName}</strong>{managerName&&<span>{managerName}</span>}<span>مدیر بانک</span></div></div>
      <nav className={shell.nav} aria-label="منوی بانک">{nav.map(([key,label,icon])=><Link key={key} href={prefix+"/"+key} data-bank-nav={key} aria-current={key==="plans"?"page":undefined} className={shell.navItem+(key==="plans"?" "+shell.navActive:"")}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></Link>)}
        <a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank" className={shell.navItem+" "+shell.logout}>خروج از حساب</a></nav>
    </aside>
  </main>;
}
