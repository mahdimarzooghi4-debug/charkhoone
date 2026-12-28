import {bankManualReviewAccess} from "@/lib/bankManualReview";
import { OrganizationPanel } from "../../OrganizationPanel";
import { BankPortalFrame, bankSections as sections } from "../../BankPortalFrame";
import { notFound } from "next/navigation";
import Link from "next/link";
import { isStaffNominationId, staffNominationPage } from "@/lib/partnerStaffNominations";
import { applicationLabels, planLabels, requestBankReadPage, requestBankReferences, bankManagerDisplayName, type BankRequestReference } from "@/lib/bankReadSummary";
import { bankPlanAuthoringWebEnabled, readBankPlanAuthoring } from "@/lib/bankPlanAuthoring";
import { readFundingEvidence, evidencePage } from "@/lib/bankFundingEvidence";
import { bankDisplay as display, bankHumanName, bankIdentityName } from "@/lib/bankDisplay";
import { bankReadContext } from "../../bankReadContext";
import {readConfirmedPayments} from "@/lib/confirmedPaymentTransport";
import {confirmedPaymentPageNumber} from "@/lib/confirmedPaymentData";
import {ConfirmedPaymentHistory} from "@/components/partners/ConfirmedPaymentHistory";
import { delegatedStaffRequest } from "../staff/staffApi";
import shell from "@/app/bank/panel.module.css";
import styles from "./bank-read.module.css";

export const dynamic = "force-dynamic";
const n=(value:number|bigint)=>value.toLocaleString("fa-IR");
const Arrow=()=> <svg className={styles.leftArrow} viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M15 5l-7 7 7 7" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"/></svg>;
const Icon=({name}:{name:string})=><img src={"/brand/bank-preview-"+name+".svg"} width={20} height={20} alt=""/>;

export default async function BankReadSummaryPage({params,searchParams}:{
  params:Promise<{kind:string;id:string;section:string}>;
  searchParams:Promise<{page?:string|string[];requestsPage?:string|string[];historyPage?:string|string[];confirmedPage?:string|string[];memberId?:string|string[]}>;
}){
  const {kind,id,section}=await params;
  if(kind==="organization"){
    const q=await searchParams;
    if(q.memberId!==undefined&&(section!=="cases"||!isStaffNominationId(q.memberId)))notFound();
    return <OrganizationPanel id={id} section={section} page={staffNominationPage(q.page)} memberId={q.memberId}/>;
  }
  const nav=sections.find(s=>s[0]===section);
  if(kind!=="bank"||!isStaffNominationId(id)||!nav)notFound();
  const query=await searchParams;
  const page=staffNominationPage(query.page), requestPage=staffNominationPage(query.requestsPage);
  const historyPage=section==="receive-pay"?evidencePage(query.historyPage):1;
  const confirmedPage=confirmedPaymentPageNumber(query.confirmedPage);if(section==="receive-pay"&&confirmedPage===null)notFound();
  const context=await bankReadContext();
  const data=await requestBankReadPage(context,id,page);
  // Read permission is still checked by the API for this exact bank, manager
  // nomination, active provisioning record, and verified phone. No fixture fallback.
  if(!data)notFound();
  // Display only, after the same access token has been accepted by the scoped API.
  // The Summary endpoint authorizes only a currently nominated bank-manager.
  const rawManagerName=bankManagerDisplayName(context.authorization);
  const managerName=bankHumanName(rawManagerName);
  const prefix="/partner/bank/"+id;
  // Each companion capability must be authorized by its own scoped endpoint, for this bank and current session.
  const [authoring,funding,staffResult,reviewAccess]=await Promise.all([
    bankPlanAuthoringWebEnabled()?readBankPlanAuthoring(context,id,1):null,
    readFundingEvidence(id,1,historyPage),
    section==="settings"?delegatedStaffRequest("bank",id,{type:"workspace",page:1}):null,
    bankManualReviewAccess(context,id),
  ]);
  const staffAccess=staffResult?.type==="workspace"?staffResult.workspace:null;
  const confirmed=(section==="receive-pay"||section==="settings")&&confirmedPage!==null?await readConfirmedPayments({
    enabled:context.enabled,authorization:context.authorization,base:context.apiBaseUrl,allowLocalHttp:context.allowLocalHttp,allowPrivateApi:context.allowInternalApiHttp
  },"bank",id,section==="settings"?1:confirmedPage):null;
  const paymentHref=(confirmed:number,history:number)=>prefix+"/receive-pay?"+new URLSearchParams({confirmedPage:String(confirmed),historyPage:String(history)});

  const authorized=[
    ...(reviewAccess?[{route:"review",label:"بررسی درخواست‌ها",caption:"ثبت تصمیم بانک",icon:"requests"}]:[]),
    ...(authoring?[{route:"plan-authoring",label:"ایجاد و مدیریت طرح‌ها",caption:authoring.canPublish?"تعریف و انتشار طرح‌های عمومی":"تعریف و آماده‌سازی طرح‌های عمومی",icon:"plans"}]:[]),
    ...(funding?[{route:"funding-evidence",label:"ثبت رسید پرداخت",caption:"ثبت و پیگیری رسید",icon:"payments"}]:[]),
  ];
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
      <th>طرح</th><th>نسخه طرح</th><th>زمان ثبت</th><th>وضعیت</th>
    </tr></thead><tbody>{rows.map(r=><tr key={r.applicationId}>
      <td>{display(r.planTitle)}</td><td>{display(r.version)}</td><td>{date(r.createdAtUtc)}</td>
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
  const capabilityLinks=(route?:string)=><div className={styles.capabilityLinks}>{authorized.filter(a=>!route||a.route===route).map(a=><Link className={styles.capabilityLink} key={a.route} href={prefix+"/"+a.route}><span className={styles.capabilityIcon}><Icon name={a.icon}/></span><span><strong>{a.label}</strong><small>{a.caption}</small></span><Arrow/></Link>)}</div>;
  return <BankPortalFrame id={id} bankName={data.bankName} managerName={managerName} section={section} allowLogout={context.allowInternalApiHttp} funding={!!funding}>
      <header className={shell.header+" "+styles.productHeader}>

        <div className={shell.headerCopy}><p className={styles.breadcrumb}>پنل بانک / {nav[1]}</p><h1>{nav[1]}</h1><p>{section==="summary"?"خلاصه وضعیت و پیگیری عملیات بانک":"اطلاعات و خدمات بانک"}</p></div>
      </header>
      {section==="summary"&&<>
        <section className={styles.welcome}><div><span className={styles.welcomeEyebrow}>میز کار بانک</span><h2>مدیریت درخواست‌ها و طرح‌های بانک</h2><p>وضعیت درخواست‌ها و خدمات ثبت‌شده برای {bankIdentityName(data.bankName)} را پیگیری کنید.</p><div className={styles.welcomeActions}>{authorized.length>0?<Link href={prefix+"/"+authorized[0].route} className={styles.welcomePrimary}><Icon name={authorized[0].icon}/>{authorized[0].label}<Arrow/></Link>:<Link href={prefix+"/requests"} className={styles.welcomePrimary}><Icon name="requests"/>مشاهده درخواست‌ها<Arrow/></Link>}{authorized.length>0&&<Link href={prefix+"/requests"} className={styles.welcomeSecondary}>مشاهده درخواست‌ها<Arrow/></Link>}</div></div><div className={styles.welcomeStatus}><span className={styles.activePill}>حساب فعال</span><strong>{n(pendingCount)} درخواست</strong><small>در انتظار بررسی در طرح‌های این صفحه</small></div></section>
        {metrics}
        {authorized.length>0&&<section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>عملیات مجاز حساب شما</h2></div>{capabilityLinks()}</section>}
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
        {reviewAccess&&capabilityLinks("review")}
        {metrics}
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>درخواست‌های رسیده به بانک</h2>{visibleRefs&&<a href={prefix+"/reports/bank-requests"} className={styles.primaryLink}>خروجی اکسل</a>}</div>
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
          {plans.flatMap(p=>p.applications.length?p.applications.map(c=><tr key={JSON.stringify([p.planId,p.version,c.status])}><td>{display(p.title)}</td><td>{display(p.version)}</td><td>{applicationLabels[c.status]}</td><td>{n(c.count)}</td></tr>):
            [<tr key={JSON.stringify([p.planId,p.version])}><td>{display(p.title)}</td><td>{display(p.version)}</td><td>درخواستی ثبت نشده</td><td>{n(0)}</td></tr>])}
          </tbody></table>
        </div>}{pagination}</section>
      </>}
      {section==="plans"&&<>
        {authoring&&capabilityLinks("plan-authoring")}
        <section className={styles.metrics} aria-label="خلاصه طرح‌های این صفحه">
          {metric("طرح‌های منتشرشده",planCount,"در این صفحه","plans",true)}
          {metric("طرح‌های عمومی",plans.filter(p=>p.scope==="Public").length,"در این صفحه","home")}
          {metric("طرح‌های سازمانی",plans.filter(p=>p.scope==="Organizational").length,"در این صفحه","requests")}
        </section>
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>طرح‌های بانک</h2><a href={prefix+"/reports/bank-plans"} className={styles.primaryLink}>خروجی اکسل</a></div>
          {plans.length===0?empty("در این صفحه طرحی برای بانک ثبت نشده است.","plans"):<div className={shell.tableWrap}>
          <table className={styles.table} aria-label="نسخه‌های ثبت‌شده طرح‌های بانک"><thead><tr><th>نام طرح</th><th>نوع</th><th>مدت</th><th>نسخه</th><th>وضعیت</th><th>شرایط طرح</th></tr></thead><tbody>
            {plans.map(p=><tr key={JSON.stringify([p.planId,p.version])}><td>{display(p.title)}</td><td>{p.scope==="Public"?"عمومی":"سازمانی"}</td><td>{n(p.termMonths)} ماه</td><td>{display(p.version)}</td><td><span className={styles.statusChip+" "+(p.status==="Published"?styles.approved:p.status==="Draft"?styles.waiting:styles.neutral)}>{planLabels[p.status]}</span></td>
              <td><details className={styles.terms}><summary>مشاهده</summary><span>{display(p.interestTerms)}</span></details></td>
            </tr>)}</tbody></table></div>}
          {pagination}
        </section>
      </>}
      {section==="receive-pay"&&<>
        {funding&&capabilityLinks("funding-evidence")}
        <ConfirmedPaymentHistory data={confirmed} scope="bank" href={p=>paymentHref(p,historyPage)} exportHref={prefix+"/reports/bank-confirmed-payments"}/>
        {funding&&<section className={styles.surface}>
          <div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>رسیدهای ارسالی بانک</h2><a href={prefix+"/reports/bank-funding"} className={styles.primaryLink}>خروجی اکسل</a></div>
          <p className={styles.smallNote}>این رسیدها در انتظار بررسی مالی هستند و به معنی پرداخت تأییدشده نیستند.</p>
          {funding.items.length===0?empty("در این صفحه رسیدی ثبت نشده است.","payments"):
            <div className={shell.tableWrap}><table className={styles.table} aria-label="رسیدهای ارسالی بانک">
              <thead><tr><th>شماره مرجع بانکی</th><th>مبلغ رسید</th><th>زمان انتقال</th><th>زمان ثبت</th><th>وضعیت</th></tr></thead>
              <tbody>{funding.items.map(e=>{
                const rial=BigInt(e.amountRial);
                return <tr key={e.id}><td><bdi dir="ltr">{e.bankReference}</bdi></td><td>{rial%10n===0n?n(rial/10n)+" تومان":n(rial)+" ریال"}</td><td>{date(e.paidAtUtc)}</td><td>{date(e.createdAtUtc)}</td><td><span className={styles.statusChip+" "+styles.waiting}>در انتظار بررسی مالی</span></td></tr>;
              })}</tbody>
            </table></div>}
          <nav className={styles.pagination} aria-label="صفحه‌های رسیدها">
            {historyPage>1&&<Link href={paymentHref(confirmedPage??1,historyPage-1)}>صفحه قبل</Link>}
            <span>صفحه {n(historyPage)}</span>
            {funding.historyHasMore&&historyPage<10000&&<Link href={paymentHref(confirmedPage??1,historyPage+1)}>صفحه بعد</Link>}
          </nav>
        </section>}
      </>}
      {section==="settings"&&<>
        <div className={styles.settingsGrid}>
          <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>مشخصات حساب</h2></div>
            {managerName&&info("نام و نام خانوادگی",managerName)}{info("مجموعه",bankIdentityName(data.bankName))}{info("سمت","مدیر بانک")}{info("وضعیت حساب","فعال")}
          </section>
          <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>دسترسی‌ها</h2></div>
            {info("مشاهده طرح‌ها و خلاصه درخواست‌ها","مجاز")}{info("ایجاد و مدیریت طرح‌ها",authoring?"مجاز":"در دسترس نیست")}{info("ثبت و پیگیری رسید پرداخت",funding?"مجاز":"در دسترس نیست")}{info("سوابق پرداخت تأییدشده",confirmed?"مجاز":"در دسترس نیست")}{info("مدیریت کارکنان",staffAccess?"مجاز":"در حال حاضر در دسترس نیست")}
          </section>
        </div>
        <section className={styles.surface}><div className={styles.sectionHeading}><h2 className={shell.sectionTitle}>مدیریت کارکنان</h2></div>{staffAccess?<><p className={styles.smallNote}>کارکنان و دسترسی‌های مجاز را مدیریت کنید.</p><Link className={styles.primaryLink} href={prefix+"/staff"}>مدیریت کارکنان <span dir="ltr" aria-hidden="true">‹</span></Link></>:<p className={styles.smallNote} role="status">مدیریت کارکنان در حال حاضر در دسترس نیست.</p>}</section>
      </>}
  </BankPortalFrame>;
}
