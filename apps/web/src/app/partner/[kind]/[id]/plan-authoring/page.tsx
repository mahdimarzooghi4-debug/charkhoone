import {randomUUID} from "node:crypto";
import Link from "next/link";
import {notFound} from "next/navigation";
import {bankReadContext} from "../../bankReadContext";
import {bankManagerDisplayName} from "@/lib/bankReadSummary";
import {bankDisplay,bankHumanName,bankIdentityName} from "@/lib/bankDisplay";
import {bankPlanAuthoringWebEnabled,isBankPlanId,readBankPlanAuthoring,parseBankPlanDetails,type BankPlanSource} from "@/lib/bankPlanAuthoring";
import shell from "@/app/bank/panel.module.css";
import styles from "./page.module.css";
import BankPlanStructuredFields from "./BankPlanStructuredFields";
import product from "../[section]/bank-read.module.css";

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
  const managerName=bankHumanName(bankManagerDisplayName(context.authorization));
  const prefix="/partner/bank/"+id, path=prefix+"/plan-authoring";
  const nav=[["summary","خانه","home"],["requests","درخواست‌ها","requests"],["plans","طرح‌ها","plans"],["receive-pay","دریافت و پرداخت","payments"],["settings","تنظیمات","settings"]] as const;
  const n=(value:number)=>value.toLocaleString("fa-IR");
  const fields=(title="",terms="",detailsJson:string|null=null)=><BankPlanStructuredFields details={parseBankPlanDetails(detailsJson)} organizations={data.organizations} title={title} terms={terms}/>;
  const brokerages=data.brokerages??[];
  const eligible=(relationship?:string)=>!!relationship&&brokerages.some(b=>b.relationshipId===relationship);
  const brokerageField=(relationship?:string)=>data.brokerageBindingEnabled?<label className={styles.fieldWide}>کارگزاری مقصد تأمین منابع
    <select name="brokerageRelationshipId" defaultValue={eligible(relationship)?relationship:""}>
      <option value="">انتخاب کارگزاری مجاز</option>{brokerages.map(b=><option key={b.relationshipId} value={b.relationshipId}>{bankDisplay(b.name)}</option>)}
    </select>
    {brokerages.length===0&&<small className={styles.helper}>هنوز کارگزاری مجاز برای این بانک تعیین نشده است.</small>}
    {relationship&&!eligible(relationship)&&<small className={styles.helper}>کارگزاری قبلی دیگر قابل انتخاب نیست. برای نسخه جدید، کارگزاری مجاز را تعیین کنید.</small>}
  </label>:null;
  const draft=(source?:BankPlanSource)=><form action={path+"/actions"} method="post" className={styles.form}>
    <input type="hidden" name="action" value="create"/><input type="hidden" name="id" value={randomUUID()}/>
    <input type="hidden" name="sourceVersionId" value={source?.id??""}/>
    {fields(source?.title??"",source?.interestTerms??"",source?.detailsJson??null)}{brokerageField(source?.brokerageRelationshipId)}<button className={styles.primary} type="submit">ذخیره پیش‌نویس</button>
  </form>;
  return <main className={shell.page+" "+product.productPanel} dir="rtl">
    <section className={shell.mainContent+" "+product.productMain}>
      <header className={shell.header+" "+product.productHeader}>
        <div className={shell.headerCopy}><p className={product.breadcrumb}>پنل بانک / طرح‌ها</p><h1>مدیریت طرح‌های بانک</h1><p>تعریف طرح‌های عمومی و اختصاصی تأمین مالی</p></div></header>
      <Link href={prefix+"/plans"} className={styles.back}>بازگشت به طرح‌ها <span dir="ltr" aria-hidden="true">‹</span></Link>
      {q.result==="saved"&&<p className={styles.success} role="status">عملیات با موفقیت ثبت شد.</p>}
      {q.result==="error"&&<p className={styles.error} role="alert">عملیات ثبت نشد. اطلاعات و وضعیت طرح را دوباره بررسی کنید.</p>}
      {!data.canPublish&&<p className={styles.notice}>می‌توانید پیش‌نویس ثبت کنید. انتشار طرح پس از ثبت اتصال معتبر بانک امکان‌پذیر است.</p>}
      <section className={styles.card}><header className={styles.heading}><div><h2>ایجاد طرح تأمین مالی</h2><p className={styles.helper}>مشخصات طرح و شرایط مالی را وارد کنید.</p></div><span className={styles.chip}>پیش‌نویس</span></header>{draft()}</section>
      <section className={styles.card}><header className={styles.heading}><div><h2>پیش‌نویس‌ها</h2><p className={styles.helper}>طرح‌های آماده‌سازی شده در این صفحه</p></div><span className={styles.chip}>{n(data.drafts.length)} طرح</span></header>{data.drafts.length===0?<p className={styles.empty}>پیش‌نویسی در این صفحه ثبت نشده است.</p>:data.drafts.map(item=><article key={item.id} className={styles.item}>
        <header className={styles.heading}><h3>{bankDisplay(item.title)}</h3><span className={styles.draftChip}>پیش‌نویس</span></header>
        <form action={path+"/actions"} method="post" className={styles.form}>
          <input type="hidden" name="action" value="edit"/><input type="hidden" name="id" value={item.id}/>
          <input type="hidden" name="expectedTitle" value={item.title}/><input type="hidden" name="expectedTerms" value={item.interestTerms}/><input type="hidden" name="expectedDetailsJson" value={item.detailsJson??""}/>{fields(item.title,item.interestTerms,item.detailsJson)}{data.brokerageBindingEnabled&&<input type="hidden" name="expectedBrokerageRelationshipId" value={item.brokerageRelationshipId??""}/>}
          {brokerageField(item.brokerageRelationshipId)}
          <button type="submit" className={styles.secondary}>ذخیره تغییرات</button>
        </form>
        {data.brokerageBindingEnabled&&!eligible(item.brokerageRelationshipId)?<p className={styles.notice}>برای انتشار، یک کارگزاری مجاز مشخص کنید.</p>:item.detailsJson&&!data.canPublishStructured?<p className={styles.notice}>شرایط جدید ذخیره شده است. انتشار پس از آماده‌شدن خدمات مربوط به این شرایط امکان‌پذیر خواهد بود.</p>:data.canPublish&&<form action={path+"/actions"} method="post" className={styles.publish}>
          <input type="hidden" name="action" value="publish"/><input type="hidden" name="id" value={item.id}/>
          <input type="hidden" name="expectedTitle" value={item.title}/><input type="hidden" name="expectedTerms" value={item.interestTerms}/>
          {item.detailsJson&&<input type="hidden" name="expectedDetailsJson" value={item.detailsJson}/>}
          {data.brokerageBindingEnabled&&<input type="hidden" name="expectedBrokerageRelationshipId" value={item.brokerageRelationshipId??""}/>}
          <label><input type="checkbox" name="confirm" value="true" required/> شرایط ثبت‌شده را برای انتشار تأیید می‌کنم.</label>
          <button className={styles.primary} type="submit">انتشار طرح</button>
        </form>}
      </article>)}</section>
      <section className={styles.card}><header className={styles.heading}><div><h2>طرح‌های منتشرشده</h2><p className={styles.helper}>برای تغییر شرایط، نسخه جدیدی ایجاد کنید. شرایط نسخه قبلی تغییر نمی‌کند.</p></div><span className={styles.chip}>{n(data.publishedPlans.length)} طرح در این صفحه</span></header>
        {data.publishedPlans.length===0?<p className={styles.empty}>طرح منتشرشده‌ای در این صفحه نیست.</p>:data.publishedPlans.map(source=><details key={source.id} className={styles.item}>
          <summary><span><strong>{bankDisplay(source.title)}</strong><small>{data.brokerageBindingEnabled&&source.brokerageRelationshipId?(brokerages.find(b=>b.relationshipId===source.brokerageRelationshipId)?.name??"کارگزاری تعیین‌شده در نسخه قبلی")+" · ":""}ایجاد نسخه جدید</small></span><span dir="ltr" aria-hidden="true" className={styles.arrow}>‹</span></summary>{draft(source)}
        </details>)}
      </section>
      <nav className={styles.pagination} aria-label="صفحه‌ها">{page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>{(data.hasMoreDrafts||data.hasMoreSources)&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد</Link>}</nav>
    </section>
    <aside className={shell.sidebar+" "+product.productSidebar}><div className={shell.brand+" "+product.productBrand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/>
      <div className={shell.bankIdentity+" "+product.productIdentity}><strong>{bankIdentityName(data.bankName)}</strong>{managerName&&<span className={product.managerName}>{managerName}</span>}<span>مدیر بانک</span></div></div>
      <nav className={shell.nav} aria-label="منوی بانک">{nav.map(([key,label,icon])=><Link key={key} href={prefix+"/"+key} data-bank-nav={key} aria-current={key==="plans"?"page":undefined} className={shell.navItem+(key==="plans"?" "+shell.navActive:"")}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></Link>)}
        <a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank" className={shell.navItem+" "+shell.logout}><span>خروج از حساب</span></a></nav>
    </aside>
  </main>;
}
