import { OrganizationPanel } from "../../OrganizationPanel";
import { notFound } from "next/navigation";
import Link from "next/link";
import { isStaffNominationId, staffNominationPage } from "@/lib/partnerStaffNominations";
import { applicationLabels, planLabels, requestBankReadPage, requestBankReferences, bankManagerDisplayName, type BankRequestReference } from "@/lib/bankReadSummary";
import { bankReadContext } from "../../bankReadContext";
import shell from "@/app/bank/panel.module.css";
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
  // Read permission is still checked by the API for this exact bank, manager
  // nomination, active provisioning record, and verified phone. No fixture fallback.
  if(!data)notFound();
  // Display only, after the same access token has been accepted by the scoped API.
  // The Summary endpoint authorizes only a currently nominated bank-manager.
  const managerName=bankManagerDisplayName(context.authorization);
  const prefix="/partner/bank/"+id;
  const refs=section==="requests"||section==="summary"?await requestBankReferences(await bankReadContext(true),id,section==="summary"?1:requestPage):null;
  const visibleRefs=refs?.bankId===data.bankId?refs:null;
  const date=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(value));
  const plans=data.items, planCount=plans.filter(p=>p.status==="Published").length;
  const counts=plans.flatMap(p=>p.applications);
  const related=counts.reduce((sum,c)=>sum+BigInt(c.count),0n);
  const pendingCount=counts.filter(c=>c.status==="BankApprovalPending").reduce((sum,c)=>sum+BigInt(c.count),0n);
  const pending=visibleRefs?.items.filter(r=>r.status==="BankApprovalPending")??[];
  const statusClass=(r:BankRequestReference)=>r.status==="ApprovedFunded"?styles.approved:
    r.status==="FundingPending"?styles.review:styles.waiting;
  const metric=(title:string,value:number|bigint,caption:string,icon:string,primary=false)=><article className={styles.metricCard+(primary?" "+styles.metricPrimary:"")}><div className={styles.metricTop}><span>{title}</span><span className={styles.metricIcon} aria-hidden="true"><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></span></div><strong>{n(value)}</strong><small>{caption}</small></article>;
  const metrics=<section className={styles.metrics} aria-label="خلاصه طرح‌های این صفحه">
    {metric("درخواست‌های در انتظار بررسی",pendingCount,"در طرح‌های این صفحه","requests",true)}
    {metric("درخواست‌های مرتبط",related,"در طرح‌های این صفحه","home")}
    {metric("طرح‌های منتشرشده",planCount,"در این صفحه","plans")}
  </section>;
  const empty=(text:string,icon:string)=><div className={styles.emptyState} role="status"><span className={styles.emptyIcon} aria-hidden="true"><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></span><strong>{text}</strong></div>;
  const referenceTable=(home:boolean,rows:BankRequestReference[])=>!visibleRefs?
    empty("درخواست‌ها فعلاً قابل مشاهده نیستند.","requests"):
    rows.length===0?empty(home?"در این صفحه درخواستی در انتظار بررسی نیست.":"در این صفحه درخواستی ثبت نشده است.","requests"):
    <div className={shell.tableWrap}><table className={styles.table} aria-label="درخواست‌های ثبت‌شده"><thead><tr>
      <th>کد پیگیری</th><th>طرح</th><th>نسخه طرح</th><th>زمان ثبت</th><th>وضعیت</th>
    </tr></thead><tbody>{rows.map(r=><tr key={r.applicationId}>
      <td><details className={styles.reference}><summary><bdi dir="ltr">{r.applicationId.slice(0,8)}…</bdi></summary><bdi dir="ltr">{r.applicationId}</bdi></details></td>
      <td>{r.planTitle}</td><td>{r.version}</td><td>{date(r.createdAtUtc)}</td>
      <td><span className={styles.statusChip+" "+statusClass(r)}>{applicationLabels[r.status]}</span></td>
    </tr>)}</tbody></table></div>;
  const shortcuts=[
    ["requests","مشاهدهٔ همه درخواست‌ها","پیگیری وضعیت درخواست‌ها","requests"],
    ["receive-pay","دریافت و پرداخت","سوابق مالی بانک","payments"],
    ["plans","طرح‌های بانک","شرایط طرح‌های تأمین مالی","plans"],
  ] as const;
  const pagination=<nav aria-label="صفحه‌های طرح‌ها" className={styles.pagination}>
    {page>1&&<Link href={prefix+"/"+section+"?page="+(page-1)}>صفحه قبل</Link>}
    <span>صفحه {n(page)}</span>
    {data.hasMore&&page<10000&&<Link href={prefix+"/"+section+"?page="+(page+1)}>صفحه بعد</Link>}
  </nav>;
  const info=(label:string,value:string)=><div className={styles.infoRow}><span>{label}</span><strong>{value}</strong></div>;
  return <main className={shell.page+" "+styles.productPanel} dir="rtl">
    <section className={shell.mainContent+" "+styles.productMain}>
      <header className={shell.header+" "+styles.productHeader}>
        <div className={shell.userInfo}><div className={shell.userCopy}><strong>{managerName??data.bankName}</strong><span>مدیر بانک</span></div></div>
        <div className={shell.headerCopy}><p className={styles.breadcrumb}>پنل بانک / {nav[1]}</p><h1>{nav[1]}</h1><p>{section==="summary"?"خلاصه وضعیت و پیگیری عملیات بانک":"اطلاعات و خدمات بانک"}</p></div>
      </header>
      {section==="summary"&&<>
        {metrics}
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>درخواست‌های نیازمند بررسی</h2><Link className={styles.viewAll} href={prefix+"/requests"}>مشاهدهٔ همه درخواست‌ها <span dir="ltr" aria-hidden="true">‹</span></Link></div>
          {referenceTable(true,pending)}
        </section>
        <nav className={shell.section} aria-labelledby="bank-quick-links">
          <h2 className={shell.sectionTitle} id="bank-quick-links">دسترسی سریع</h2>
          <div className={shell.quickGrid}>
            {shortcuts.map(([route,title,summary,icon])=><Link key={route} href={prefix+"/"+route} className={shell.quickCard+" "+styles.quickCard}>
              <span className={shell.quickIcon} data-bank-quick={icon}><img src={"/brand/bank-preview-"+icon+".svg"} width={20} height={20} alt=""/></span>
              <span className={shell.quickCopy}><strong>{title}</strong><small>{summary}</small></span>
              <svg className={styles.leftArrow} viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M15 5l-7 7 7 7" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"/></svg>
            </Link>)}
          </div>
        </nav>
      </>}
      {section==="requests"&&<>
        {metrics}
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>درخواست‌های رسیده به بانک</h2></div>
          {referenceTable(false,visibleRefs?.items??[])}
          {visibleRefs&&<nav className={styles.pagination} aria-label="صفحه‌های درخواست">
            {requestPage>1&&<Link href={prefix+"/requests?page="+page+"&requestsPage="+(requestPage-1)}>صفحه قبل</Link>}
            <span>صفحه {n(requestPage)}</span>
            {visibleRefs.hasMore&&requestPage<10000&&<Link href={prefix+"/requests?page="+page+"&requestsPage="+(requestPage+1)}>صفحه بعد</Link>}
          </nav>}
        </section>
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>آمار وضعیت درخواست‌ها بر اساس طرح</h2></div>
        {plans.length===0?empty("در این صفحه طرحی ثبت نشده است.","plans"):<div className={shell.tableWrap}>
          <table className={styles.table}><thead><tr><th>نام طرح</th><th>نسخه</th><th>وضعیت درخواست</th><th>تعداد</th></tr></thead><tbody>
          {plans.flatMap(p=>p.applications.length?p.applications.map(c=><tr key={JSON.stringify([p.planId,p.version,c.status])}><td>{p.title}</td><td>{p.version}</td><td>{applicationLabels[c.status]}</td><td>{n(c.count)}</td></tr>):
            [<tr key={JSON.stringify([p.planId,p.version])}><td>{p.title}</td><td>{p.version}</td><td>درخواستی ثبت نشده</td><td>{n(0)}</td></tr>])}
          </tbody></table>
        </div>}{pagination}</section>
      </>}
      {section==="plans"&&<>
        <section className={styles.metrics} aria-label="خلاصه طرح‌های این صفحه">
          {metric("طرح‌های منتشرشده",planCount,"در این صفحه","plans",true)}
          {metric("طرح‌های عمومی",plans.filter(p=>p.scope==="Public").length,"در این صفحه","home")}
          {metric("طرح‌های سازمانی",plans.filter(p=>p.scope==="Organizational").length,"در این صفحه","requests")}
        </section>
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>طرح‌های بانک</h2></div>
          {plans.length===0?empty("در این صفحه طرحی برای بانک ثبت نشده است.","plans"):<div className={shell.tableWrap}>
          <table className={styles.table} aria-label="نسخه‌های ثبت‌شده طرح‌های بانک"><thead><tr><th>نام طرح</th><th>نوع</th><th>مدت</th><th>نسخه</th><th>وضعیت</th><th>شرایط طرح</th></tr></thead><tbody>
            {plans.map(p=><tr key={JSON.stringify([p.planId,p.version])}><td>{p.title}</td><td>{p.scope==="Public"?"عمومی":"سازمانی"}</td><td>{n(p.termMonths)} ماه</td><td>{p.version}</td><td><span className={styles.statusChip+" "+(p.status==="Published"?styles.approved:p.status==="Draft"?styles.waiting:styles.neutral)}>{planLabels[p.status]}</span></td>
              <td><details className={styles.terms}><summary>مشاهده</summary><span>{p.interestTerms}</span></details></td>
            </tr>)}</tbody></table></div>}
          {pagination}
        </section>
      </>}
      {section==="receive-pay"&&<section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>سوابق دریافت و پرداخت</h2></div>{empty("سوابق مالی در سطح دسترسی فعلی قابل مشاهده نیست.","payments")}</section>}
      {section==="settings"&&<>
        <div className={styles.settingsGrid}>
          <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>مشخصات حساب</h2></div>
            {managerName&&info("نام و نام خانوادگی",managerName)}{info("مجموعه",data.bankName)}{info("سمت","مدیر بانک")}{info("وضعیت حساب","فعال")}
          </section>
          <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>دسترسی‌ها</h2></div>
            {info("مشاهده طرح‌ها و خلاصه درخواست‌ها","مجاز")}{info("سوابق مالی","نیازمند مجوز جداگانه")}{info("مدیریت کارکنان","نیازمند مجوز جداگانه")}
          </section>
        </div>
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>مدیریت کارکنان</h2></div><p className={styles.smallNote}>برای معرفی کارکنان، اختیار مستقل مدیریت کارکنان لازم است.</p><Link className={styles.primaryLink} href={prefix+"/staff"}>مدیریت کارکنان <span dir="ltr" aria-hidden="true">‹</span></Link></section>
      </>}
    </section>
    <aside className={shell.sidebar+" "+styles.productSidebar}><div className={shell.brand+" "+styles.productBrand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/>
      <div className={shell.bankIdentity+" "+styles.productIdentity}><strong>{data.bankName}</strong>{managerName&&<span className={styles.managerName}>{managerName}</span>}<span>مدیر بانک</span></div></div>
      <nav className={shell.nav} aria-label="منوی بانک">{sections.map(([key,label,icon])=><Link key={key} href={prefix+"/"+key} data-bank-nav={key} aria-current={section===key?"page":undefined} className={shell.navItem+(section===key?" "+shell.navActive:"")}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt="" /></Link>)}
        {context.allowInternalApiHttp&&<a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank" className={shell.navItem+" "+shell.logout}><span>خروج از حساب</span><img src="/brand/bank-preview-logout.svg" alt="" /></a>}
      </nav>
    </aside>
  </main>;
}
