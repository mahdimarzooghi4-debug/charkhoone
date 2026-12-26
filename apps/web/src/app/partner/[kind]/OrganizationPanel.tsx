import Link from "next/link";
import { notFound } from "next/navigation";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";
import { isStaffNominationId } from "@/lib/partnerStaffNominations";
import { requestOrganizationOverview, requestAccessibleOrganizations } from "@/lib/organizationOverview";
import { faDisplay, organizationManagerDisplayName, planVersionDisplay } from "@/lib/organizationPresentation";
import { organizationContext } from "./organizationContext";
import styles from "./organization-product.module.css";

const nav=[['overview','خانه','home'],['personnel','پرسنل','personnel'],['bank-plans','طرح‌های بانکی','plans'],['cases','پرونده‌ها','cases'],['payments','دریافت و پرداخت','payments'],['settings','تنظیمات','settings']] as const;
const n=(value:number)=>value.toLocaleString("fa-IR");

function LeftArrow(){
  return <svg className={styles.arrow} viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M15 5l-7 7 7 7" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"/></svg>;
}
function Frame({children,id,name,managerName,section}:{children:React.ReactNode;id?:string;name:string;managerName?:string|null;section:string}){
 const base=id?`/partner/organization/${id}`:null;
 return <div dir="rtl" className={styles.frame} data-organization-product="true">
   <main className={styles.main}>{children}</main>
   <aside className={styles.sidebar} aria-label="ناوبری پنل سازمان">
     <div className={styles.brand}><BrandLogo className={styles.logo} source="landing"/>
       <div className={styles.identity}><strong>{faDisplay(name)}</strong>{managerName&&<span className={styles.managerName}>{managerName}</span>}<span>{base?"مدیر سازمان":"پنل سازمانی چارخونه"}</span></div>
     </div>
     <nav className={styles.nav} aria-label="منوی سازمان">{base?nav.map(([key,label,icon])=><Link className={styles.navLink+(section===key?" "+styles.navActive:"")} href={base+"/"+key} key={key} aria-current={section===key?"page":undefined} data-organization-nav={key}><span>{label}</span><SidebarIcon name={icon as SidebarIconName}/></Link>):<Link href="/partner/organization" className={styles.navLink+" "+styles.navActive} aria-current="page"><span>سازمان من</span><SidebarIcon name="home"/></Link>}</nav>
     {process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true"&&<a href="/organization-auth/sign_out?rd=/" className={styles.logout}>خروج از حساب</a>}
   </aside>
 </div>;
}
function Header({title,subtitle,name,managerName,children}:{title:string;subtitle:string;name:string;managerName?:string|null;children?:React.ReactNode}){
 return <header className={styles.header}>
  <div className={styles.headerCopy}><p className={styles.breadcrumb}>پنل سازمان / {title}</p><h1>{title}</h1><p>{subtitle}</p></div>
  <div className={styles.headerAside}><div className={styles.headerIdentity}><strong>{managerName??faDisplay(name)}</strong><span>پنل سازمانی</span></div>{children}</div>
 </header>;
}
function Surface({title,children,action}:{title:string;children:React.ReactNode;action?:React.ReactNode}){
 return <section className={styles.surface}><div className={styles.sectionHeading}><h2>{title}</h2>{action}</div>{children}</section>;
}
function EmptyState({title,icon,description}:{title:string;icon:SidebarIconName;description?:string}){
 return <div className={styles.emptyState} role="status"><span className={styles.emptyIcon} aria-hidden="true"><SidebarIcon name={icon}/></span><strong>{title}</strong>{description&&<p>{description}</p>}</div>;
}
function Metric({title,value,note,icon,primary=false}:{title:string;value:string;note:string;icon:SidebarIconName;primary?:boolean}){
 return <article className={styles.metric+(primary?" "+styles.metricPrimary:"")}><div className={styles.metricTop}><span>{title}</span><span className={styles.metricIcon} aria-hidden="true"><SidebarIcon name={icon}/></span></div><strong>{value}</strong><small>{note}</small></article>;
}
function Info({label,value}:{label:string;value:string}){
 return <div className={styles.info}><span>{label}</span><strong>{value}</strong></div>;
}
export async function OrganizationSelector(){
 const context=await organizationContext();
 const rows=await requestAccessibleOrganizations(context);if(!rows)notFound();
 return <Frame name="سازمان چارخونه" section="own"><Header title="سازمان من" subtitle="سازمان دارای دسترسی فعال برای شما" name="چارخونه"/>
  <Surface title="ورود به سازمان">{rows.length===0?<EmptyState title="در حال حاضر دسترسی فعالی به سازمان ثبت نشده است." icon="home"/>:rows.map(r=><Link key={r.id} className={styles.quickCard+" "+styles.selectorCard} href={`/partner/organization/${r.id}/overview`}><span className={styles.quickIcon}><SidebarIcon name="home"/></span><span className={styles.quickCopy}><strong>{faDisplay(r.name)}</strong><small>ورود به پنل</small></span><LeftArrow/></Link>)}</Surface>
 </Frame>;
}
export async function OrganizationPanel({id,section,page}:{id:string;section:string;page:number}){
 if(!isStaffNominationId(id)||!nav.some(x=>x[0]===section))notFound();
 const context=await organizationContext();
 const r=await requestOrganizationOverview(context,id,section==="bank-plans"?page:1);if(!r)notFound();
 // Read display-only claims after this exact manager-authorized API request
 // succeeded. Do not use display claims for authorization or expose a token.
 const managerName=organizationManagerDisplayName(context.authorization);
 const base=`/partner/organization/${id}`,name=r.organization.name,plans=r.plans.items;
 const shortcuts=[
   ['bank-plans','طرح‌های بانکی','شرایط طرح‌های مجاز سازمان','plans'],
   ['personnel','پرسنل سازمان','معرفی و وضعیت پرسنل','personnel'],
   ['cases','پرونده‌ها','پیگیری وضعیت درخواست‌ها','cases'],
   ['payments','دریافت و پرداخت','مرور وضعیت سوابق مالی','payments'],
 ] as const;
 const metrics=<section className={styles.metrics} aria-label="خلاصه وضعیت سازمان">
    <Metric title="طرح‌های قابل مشاهده" value={n(plans.length)} note={r.plans.hasMore?"در این صفحه؛ صفحات بیشتری وجود دارد":"در فهرست این صفحه"} icon="plans" primary/>
    <Metric title="پرسنل سازمان" value="قابل مشاهده نیست" note="اطلاعات پرسنل هنوز در دسترس نیست." icon="personnel"/>
    <Metric title="پرونده‌های سازمان" value="قابل مشاهده نیست" note="سوابق پرونده‌های این سازمان هنوز در دسترس نیست." icon="cases"/>
 </section>;
 const table=plans.length===0?<EmptyState title="در این صفحه طرح مجاز ثبت نشده است." icon="plans"/>:
 <div className={styles.tableWrap}><table className={styles.table} aria-label="طرح‌های بانکی منتشرشده سازمان">
   <colgroup><col className={styles.bankCol}/><col className={styles.titleCol}/><col className={styles.versionCol}/><col className={styles.termCol}/><col className={styles.termsCol}/></colgroup>
   <thead><tr><th scope="col">بانک</th><th scope="col">نام طرح</th><th scope="col">نسخه</th><th scope="col">مدت</th><th scope="col">شرایط سود</th></tr></thead>
   <tbody>{plans.map(p=><tr key={p.id}><td>{faDisplay(p.bankName)}</td><td><strong>{faDisplay(p.title)}</strong></td><td>{planVersionDisplay(p.version)}</td><td>{n(p.termMonths)} ماه</td><td><details className={styles.terms}><summary>مشاهده شرایط</summary><p>{faDisplay(p.interestTerms)}</p></details></td></tr>)}</tbody>
 </table></div>;
 const emptyPages={
    personnel:{title:"پرسنل",subtitle:"معرفی و بررسی وضعیت پرسنل سازمان",heading:"فهرست پرسنل",icon:"personnel",empty:"اطلاعات پرسنل هنوز در دسترس نیست."},
    cases:{title:"پرونده‌ها",subtitle:"پیگیری وضعیت درخواست‌ها و پرونده‌های سازمان",heading:"سوابق پرونده‌ها",icon:"cases",empty:"سوابق پرونده‌ها هنوز در دسترس نیست."},
    payments:{title:"دریافت و پرداخت",subtitle:"مرور وضعیت سوابق مالی سازمان",heading:"سوابق دریافت و پرداخت",icon:"payments",empty:"سوابق پرداخت‌ها هنوز در دسترس نیست."},
 } as const;
 return <Frame id={id} name={name} managerName={managerName} section={section}>
 {section==="overview"?<>
   <Header title="خانه" subtitle="خلاصه وضعیت و پیگیری عملیات سازمان" name={name} managerName={managerName}/>
   {metrics}
   <Surface title="آخرین وضعیت پرونده‌ها"><EmptyState title="سوابق پرونده‌های این سازمان هنوز در دسترس نیست." icon="cases"/></Surface>
   <section aria-labelledby="org-quick-links"><h2 className={styles.sectionTitle} id="org-quick-links">مسیرهای پیگیری · دسترسی سریع</h2><div className={styles.quickGrid}>
     {shortcuts.map(([route,title,note,icon])=><Link href={base+"/"+route} key={route} className={styles.quickCard} data-organization-quick={route}><span className={styles.quickIcon} aria-hidden="true"><SidebarIcon name={icon}/></span><span className={styles.quickCopy}><strong>{title}</strong><small>{note}</small></span><LeftArrow/></Link>)}
   </div></section>
 </>:
 section==="bank-plans"?<>
   <Header title="طرح‌های بانکی" subtitle="طرح‌های منتشرشده و مجاز همین سازمان" name={name} managerName={managerName}/>
   <div className={styles.planMetrics}><Metric title="طرح‌های این صفحه" value={n(plans.length)} note={r.plans.hasMore?"صفحات بیشتری وجود دارد":"فهرست طرح‌های مجاز"} icon="plans" primary/></div>
   <Surface title="طرح‌های بانک برای سازمان">{table}
     <nav className={styles.pagination} aria-label="صفحه‌بندی طرح‌ها">{page>1&&<Link href={base+"/bank-plans?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{r.plans.hasMore&&page<10000&&<Link href={base+"/bank-plans?page="+(page+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
   </Surface>
 </>:
 section==="settings"?<>
   <Header title="تنظیمات" subtitle="مشخصات و دسترسی‌های سازمان" name={name} managerName={managerName}/>
   <div className={styles.settingsGrid}>
     <Surface title="مشخصات حساب">{managerName&&<Info label="نام و نام خانوادگی" value={managerName}/>}<Info label="نام سازمان" value={faDisplay(name)}/><Info label="سمت" value="مدیر سازمان"/></Surface>
     <Surface title="دسترسی‌ها"><Info label="مشاهده طرح‌های مجاز" value="مجاز"/><Info label="پرسنل و پرونده‌ها" value="قابل مشاهده نیست"/><Info label="سوابق مالی" value="قابل مشاهده نیست"/></Surface>
   </div>
   {process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED==="true"&&<Surface title="مدیریت کارکنان"><p className={styles.note}>برای معرفی کارکنان، اختیار مستقل مدیریت کارکنان لازم است.</p><Link className={styles.primaryLink} href={base+"/staff"}>مدیریت کارکنان <LeftArrow/></Link></Surface>}
 </>:
 (()=>{const current=emptyPages[section as keyof typeof emptyPages];return <><Header title={current.title} subtitle={current.subtitle} name={name} managerName={managerName}/><Surface title={current.heading}><EmptyState title={current.empty} icon={current.icon}/></Surface></>;})()}
 </Frame>;
}
