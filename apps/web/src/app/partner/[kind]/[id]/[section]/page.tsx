import { OrganizationPanel } from "../../OrganizationPanel";
import { notFound } from "next/navigation";
import Link from "next/link";
import { isStaffNominationId, staffNominationPage } from "@/lib/partnerStaffNominations";
import { applicationLabels, planLabels, requestBankReadPage, requestBankReferences, type BankRequestReference } from "@/lib/bankReadSummary";
import { bankReadContext } from "../../bankReadContext";
import shell from "@/app/bank/panel.module.css";
import planShell from "@/app/bank/plans/page.module.css";
import styles from "./bank-read.module.css";

export const dynamic = "force-dynamic";
const sections=[
  ["summary","خانه","home"],
  ["requests","درخواست‌ها","requests"],
  ["plans","طرح‌ها","plans"],
  ["receive-pay","دریافت و پرداخت","payments"],
  ["settings","تنظیمات","settings"],
] as const;
const n=(value:number|bigint)=>value.toLocaleString("fa-IR");
export default async function BankReadSummaryPage({params,searchParams}:{
  params:Promise<{kind:string;id:string;section:string}>;
  searchParams:Promise<{page?:string|string[];requestsPage?:string|string[]}>;
}){
  const {kind,id,section}=await params;
  if(kind==="organization")return <OrganizationPanel id={id} section={section} page={staffNominationPage((await searchParams).page)}/>;
  const nav=sections.find(s=>s[0]===section);
  if(kind!=="bank"||!isStaffNominationId(id)||!nav)notFound();
  const query=await searchParams;
  const page=staffNominationPage(query.page), requestPage=staffNominationPage(query.requestsPage);
  const context=await bankReadContext();
  const data=await requestBankReadPage(context,id,page);
  // Denied, disabled, bad data, wrong partner or missing grant never show a
  // sample bank, sample case or even real data from a different bank.
  if(!data)notFound();
  const prefix="/partner/bank/"+id;
  const refs=section==="requests"||section==="summary"?await requestBankReferences(await bankReadContext(true),id,section==="summary"?1:requestPage):null;
  const visibleRefs=refs?.bankId===data.bankId?refs:null;
  const date=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(value));
  const plans=data.items;
  const planCount=plans.filter(p=>p.status==="Published").length;
  const pending=visibleRefs?.items.filter(r=>r.status==="BankApprovalPending")??[];
  const statusClass=(r:BankRequestReference)=>r.status==="ApprovedFunded"?shell.statusApproved:
    r.status==="FundingPending"?shell.statusReview:shell.statusReady;
  const referenceTable=(home:boolean,rows:BankRequestReference[])=><div className={shell.tableWrap}>
    <div className={home?shell.table:shell.requestsTable} role="table" aria-label="درخواست‌های ثبت‌شده">
      <div className={home?shell.tableHeader:shell.requestsHeader} role="row">
        <span role="columnheader">اقدام</span><span role="columnheader">وضعیت</span><span role="columnheader">زمان ثبت</span>
        <span role="columnheader">مبلغ درخواست</span><span role="columnheader">طرح</span>
        {!home&&<span role="columnheader">نسخه طرح</span>}<span role="columnheader">شناسه درخواست</span>
      </div>
      {!visibleRefs?<p role="status" className={styles.tableEmpty}>دسترسی مشاهده درخواست‌ها فعال نیست یا اطلاعات در دسترس نیست.</p>:
        rows.length===0?<p role="status" className={styles.tableEmpty}>{home?"در این صفحه درخواستی در انتظار تأیید بانک نیست.":"در این صفحه درخواست مجازی ثبت نشده است."}</p>:
        rows.map(r=><div key={r.applicationId} className={home?shell.tableRow:shell.requestsRow} role="row">
          <span role="cell" className={styles.noAction}>—</span><span role="cell" className={statusClass(r)}>{applicationLabels[r.status]}</span>
          <span role="cell" className={shell.date}>{date(r.createdAtUtc)}</span><span role="cell">در دسترس نیست</span>
          <span role="cell">{r.planTitle}{home&&<> · {r.version}</>}</span>
          {!home&&<span role="cell">{r.version}</span>}<span role="cell" className={styles.reference}><bdi>{r.applicationId}</bdi></span>
        </div>)}
    </div>
  </div>;
  const shortcuts=[
    ["requests","مشاهدهٔ همه درخواست‌ها","فهرست درخواست‌ها و وضعیت آن‌ها","requests"],
    ["receive-pay","تاریخچهٔ دریافت و پرداخت","مشاهده وضعیت دسترسی به سوابق مالی","payments"],
    ["plans","طرح‌های بانک","فهرست طرح‌های ثبت‌شده تسهیلات","plans"],
  ] as const;
  const pagination=<nav aria-label="صفحه‌های طرح‌ها" className={styles.pagination}>
    {page>1&&<Link href={prefix+"/"+section+"?page="+(page-1)}>صفحه قبل</Link>}
    <span>صفحه {n(page)}</span>
    {data.hasMore&&page<10000&&<Link href={prefix+"/"+section+"?page="+(page+1)}>صفحه بعد</Link>}
  </nav>;
  return <main className={shell.page+" "+(section==="summary"||section==="requests"?shell.reviewedPanel:"")} dir="rtl">
    <section className={shell.mainContent}>
      <header className={shell.header}>
        <div className={shell.userInfo}><div className={shell.userCopy}><strong>{data.bankName}</strong><span>دسترسی فقط خواندنی</span></div><img className={shell.avatar} src="/brand/bank-mark.svg" alt="" width={40} height={40}/></div>
        <div className={shell.headerCopy}><h1>{nav[1]}</h1><p>{section==="summary"?"درخواست‌های ثبت‌شده و دسترسی به سوابق بانک":"اطلاعات ثبت‌شده چارخونه"}</p></div>
      </header>
      {section==="summary"&&<>
        <section className={shell.section}>
          <h2 className={shell.sectionTitle}>درخواست‌های نیازمند بررسی</h2>
          {referenceTable(true,pending)}
          <Link className={shell.viewAll} href={prefix+"/requests"}>مشاهدهٔ همه درخواست‌ها</Link>
        </section>
        <nav className={shell.section} aria-labelledby="bank-quick-links">
          <h2 className={shell.sectionTitle} id="bank-quick-links">دسترسی سریع</h2>
          <div className={shell.quickGrid}>
            {shortcuts.map(([route,title,summary,icon])=><Link key={route} href={prefix+"/"+route} className={shell.quickCard}>
              <span className={shell.quickIcon} data-bank-quick={icon}><img src={"/brand/bank-preview-"+icon+".svg"} width={20} height={20} alt=""/></span>
              <span className={shell.quickCopy}><strong>{title}</strong><small>{summary}</small></span>
              <span className={shell.quickArrow} aria-hidden="true">‹</span>
            </Link>)}
          </div>
        </nav>
      </>}
      {section==="requests"&&<>
        <section className={shell.section}><h2 className={shell.sectionTitle}>درخواست‌های رسیده به مرحله بانک</h2>
          {referenceTable(false,visibleRefs?.items??[])}
          <p className={styles.smallNote}>فهرست متقاضیان، مدارک و عملیات بررسی و تأیید بانکی در این مرحله فعال نیست.</p>
          {visibleRefs&&<nav className={styles.pagination} aria-label="صفحه‌های مراجع درخواست">
            {requestPage>1&&<Link href={prefix+"/requests?page="+page+"&requestsPage="+(requestPage-1)}>صفحه قبل</Link>}
            <span>صفحه {n(requestPage)}</span>
            {visibleRefs.hasMore&&requestPage<10000&&<Link href={prefix+"/requests?page="+page+"&requestsPage="+(requestPage+1)}>صفحه بعد</Link>}
          </nav>}
        </section>
        <h2 className={shell.sectionTitle}>آمار وضعیت درخواست‌ها بر اساس طرح و نسخه</h2>
        <p>فهرست متقاضیان، مدارک و عملیات بررسی و تأیید بانکی در این مرحله فعال نیست.</p>
        {plans.length===0?<p className={styles.notice}>در این صفحه طرحی برای بانک ثبت نشده است.</p>:<div className={shell.tableWrap}>
          <table className={styles.table}><thead><tr><th>نام طرح</th><th>نسخه</th><th>وضعیت پرونده در چارخونه</th><th>تعداد مرتبط</th></tr></thead><tbody>
          {plans.flatMap(p=>p.applications.length?p.applications.map(c=><tr key={JSON.stringify([p.planId,p.version,c.status])}><td>{p.title}</td><td>{p.version}</td><td>{applicationLabels[c.status]}</td><td>{n(c.count)}</td></tr>):
            [<tr key={JSON.stringify([p.planId,p.version])}><td>{p.title}</td><td>{p.version}</td><td>درخواستی مرتبط ثبت نشده</td><td>{n(0)}</td></tr>])}
          </tbody></table>
        </div>}
        {pagination}
      </>}
      {section==="plans"&&<>
        <section className={planShell.kpis}>
          <div className={planShell.kpi}><span>طرح‌های سازمانی در این صفحه</span><strong>{n(plans.filter(p=>p.scope==="Organizational").length)} طرح</strong></div>
          <div className={planShell.kpi}><span>طرح عمومی در این صفحه</span><strong>{n(plans.filter(p=>p.scope==="Public").length)} طرح</strong></div>
          <div className={planShell.kpi}><span>طرح‌های منتشرشده در این صفحه</span><strong>{n(planCount)} طرح</strong></div>
        </section>
        <section className={planShell.tableWrap}>
          <div className={planShell.table} role="table" aria-label="نسخه‌های ثبت‌شده طرح‌های بانک">
            <div className={planShell.tableHeader} role="row">
              <span role="columnheader">شرایط ثبت‌شده</span><span role="columnheader">وضعیت</span><span role="columnheader">نسخه</span>
              <span role="columnheader">مدت</span><span role="columnheader">حداقل رتبه اعتباری</span><span role="columnheader">سقف تأمین مالی</span><span role="columnheader">نوع</span><span role="columnheader">نام طرح</span>
            </div>
            {plans.length===0?<div role="status" className={planShell.emptyState}>در این صفحه طرحی برای بانک ثبت نشده است.</div>:plans.map(p=><div role="row" key={JSON.stringify([p.planId,p.version])} className={planShell.tableRow}>
              <details className={styles.terms}><summary>مشاهده</summary><span>{p.interestTerms}</span></details>
              <span role="cell" className={planShell.status+" "+(p.status==="Published"?planShell.active:p.status==="Draft"?planShell.draft:planShell.inactive)}>{planLabels[p.status]}</span>
              <span role="cell">{p.version}</span><span role="cell">{n(p.termMonths)} ماه</span>
              <span role="cell">در دسترس نیست</span><span role="cell">در دسترس نیست</span>
              <span role="cell">{p.scope==="Public"?"عمومی":"سازمانی"}</span>
              <span role="cell" className={planShell.nameCell}><strong>{p.title}</strong></span>
            </div>)}
          </div>
        </section>
        <p className={styles.smallNote}>ایجاد، ویرایش و انتشار طرح از این پنل فعال نیست.</p>
        {pagination}
      </>}
      {section==="receive-pay"&&<article className={styles.notice}><h2>سوابق دریافت و پرداخت</h2><p>داده و عملیات مالی بانک هنوز در این دسترسی مجاز نیست. مانده یا تراکنشی از شمارش پرونده‌ها استنباط نمی‌شود.</p></article>}
      {section==="settings"&&<article className={styles.notice}><h2>تنظیمات و دسترسی</h2><p>این دسترسی برای مشاهده خلاصه ثبت‌شده و فقط خواندنی است. تغییرات دسترسی توسط مدیریت مرکزی بررسی می‌شود.</p><p>معرفی کارکنان، مجوز مستقل لازم دارد.</p><Link href={prefix+"/staff"}>معرفی کارکنان (در صورت دسترسی مستقل)</Link></article>}
    </section>
    <aside className={shell.sidebar}><div className={shell.brand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/><div className={shell.bankIdentity}><strong>{data.bankName}</strong><span>دسترسی مشاهده اطلاعات</span></div></div>
      <nav className={shell.nav} aria-label="منوی بانک">{sections.map(([key,label,icon])=><Link key={key} href={prefix+"/"+key} data-bank-nav={key} aria-current={section===key?"page":undefined} className={shell.navItem+(section===key?" "+shell.navActive:"")}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt="" /></Link>)}
        {context.allowInternalApiHttp&&<a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank" className={shell.navItem+" "+shell.logout}><span>خروج از حساب</span><img src="/brand/bank-preview-logout.svg" alt="" /></a>}
      </nav>
    </aside>
  </main>;
}
