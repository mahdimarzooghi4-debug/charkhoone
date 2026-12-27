import Link from "next/link";
import { notFound, redirect } from "next/navigation";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";
import { isStaffNominationId } from "@/lib/partnerStaffNominations";
import { requestOrganizationOverview, requestAccessibleOrganizations } from "@/lib/organizationOverview";
import { faDisplay, organizationIdentityName, organizationManagerDisplayName, planVersionDisplay } from "@/lib/organizationPresentation";
import { organizationContext } from "./organizationContext";
import { delegatedStaffRequest } from "./[id]/staff/staffApi";
import styles from "./organization-product.module.css";
import {readBeneficiaryRoster} from "@/lib/organizationBeneficiaryRoster";
import {requestOrganizationAcceptanceAccess} from "@/lib/organizationPlanAcceptance";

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
       <div className={styles.identity}><strong>{organizationIdentityName(name)}</strong>{managerName&&<span className={styles.managerName}>{managerName}</span>}<span>{base?"مدیر سازمان":"پنل سازمانی چارخونه"}</span></div>
     </div>
     <nav className={styles.nav} aria-label="منوی سازمان">{base?nav.map(([key,label,icon])=><Link className={styles.navLink+(section===key?" "+styles.navActive:"")} href={base+"/"+key} key={key} aria-current={section===key?"page":undefined} data-organization-nav={key}><span>{label}</span><SidebarIcon name={icon as SidebarIconName}/></Link>):<Link href="/partner/organization" className={styles.navLink+" "+styles.navActive} aria-current="page"><span>سازمان من</span><SidebarIcon name="home"/></Link>}</nav>
     {process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true"&&<a href="/organization-auth/sign_out?rd=/" className={styles.logout}>خروج از حساب</a>}
   </aside>
 </div>;
}
function Header({title,subtitle,children}:{title:string;subtitle:string;name:string;managerName?:string|null;children?:React.ReactNode}){
 return <header className={styles.header}>
  <div className={styles.headerCopy}><p className={styles.breadcrumb}>پنل سازمان / {title}</p><h1>{title}</h1><p>{subtitle}</p></div>
  {children&&<div className={styles.headerAside}>{children}</div>}
 </header>;
}
function Surface({title,children,action}:{title:string;children:React.ReactNode;action?:React.ReactNode}){
 return <section className={styles.surface}><div className={styles.sectionHeading}><h2>{title}</h2>{action}</div>{children}</section>;
}
function EmptyState({title,icon,description}:{title:string;icon:SidebarIconName;description?:string}){
 return <div className={styles.emptyState} role="status"><span className={styles.emptyIcon} aria-hidden="true"><SidebarIcon name={icon}/></span><strong>{title}</strong>{description&&<p>{description}</p>}</div>;
}
function Info({label,value}:{label:string;value:string}){
 return <div className={styles.info}><span>{label}</span><strong>{value}</strong></div>;
}
export async function OrganizationSelector(){
 const context=await organizationContext();
 const rows=await requestAccessibleOrganizations(context);if(!rows)notFound();
 if(rows.length===1)redirect("/partner/organization/"+encodeURIComponent(rows[0].id)+"/overview");
 return <Frame name="سازمان چارخونه" section="own"><Header title="سازمان من" subtitle="سازمان دارای دسترسی فعال برای شما" name="چارخونه"/>
  <Surface title="ورود به سازمان">{rows.length===0?<EmptyState title="در حال حاضر دسترسی فعالی به سازمان ثبت نشده است." icon="home"/>:rows.map(r=><Link key={r.id} className={styles.quickCard+" "+styles.selectorCard} href={`/partner/organization/${r.id}/overview`}><span className={styles.quickIcon}><SidebarIcon name="home"/></span><span className={styles.quickCopy}><strong>{organizationIdentityName(r.name)}</strong><small>ورود به پنل</small></span><LeftArrow/></Link>)}</Surface>
 </Frame>;
}
export async function OrganizationPanel({id,section,page,rosterResult}:{id:string;section:string;page:number;rosterResult?:"saved"|"error"}){
 if(!isStaffNominationId(id)||!nav.some(x=>x[0]===section))notFound();
 const context=await organizationContext();
 const r=await requestOrganizationOverview(context,id,section==="bank-plans"?page:1);if(!r)notFound();
 // Read display-only claims after this exact manager-authorized API request
 // succeeded. Do not use display claims for authorization or expose a token.
 const managerName=organizationManagerDisplayName(context.authorization);
 const base=`/partner/organization/${id}`,name=r.organization.name,plans=r.plans.items;
 const staffResult=section==="settings"||section==="personnel"?await delegatedStaffRequest("organization",id,{type:"workspace",page:1}):null;
 const staffAccess=staffResult?.type==="workspace"?staffResult.workspace:null;
 const acceptanceAccess=section==="bank-plans"?await requestOrganizationAcceptanceAccess(context,id):false;
 const roster=section==="personnel"||section==="overview"||section==="settings"?await readBeneficiaryRoster(context,id,section==="personnel"?page:1):null;
 const shortcuts=[
   ['bank-plans','طرح‌های بانکی','شرایط طرح‌های مجاز سازمان','plans'],
   ['personnel','پرسنل سازمان','معرفی و وضعیت پرسنل','personnel'],
   ['cases','پرونده‌ها','پیگیری وضعیت درخواست‌ها','cases'],
   ['payments','دریافت و پرداخت','مرور وضعیت سوابق مالی','payments'],
 ] as const;
 const table=plans.length===0?<EmptyState title="در این صفحه طرح مجاز ثبت نشده است." icon="plans"/>:
 <div className={styles.tableWrap}><table className={styles.table} aria-label="طرح‌های بانکی منتشرشده سازمان">
   <colgroup><col className={styles.bankCol}/><col className={styles.titleCol}/><col className={styles.versionCol}/><col className={styles.termCol}/><col className={styles.termsCol}/>{acceptanceAccess&&<col/>}</colgroup>
   <thead><tr><th scope="col">بانک</th><th scope="col">نام طرح</th><th scope="col">نسخه</th><th scope="col">مدت</th><th scope="col">شرایط سود</th>{acceptanceAccess&&<th scope="col">پذیرش طرح</th>}</tr></thead>
   <tbody>{plans.map((p,index)=><tr key={p.id} id={"organization-plan-"+(index+1)}><td>{faDisplay(p.bankName)}</td><td><strong>{faDisplay(p.title)}</strong></td><td>{planVersionDisplay(p.version)}</td><td>{n(p.termMonths)} ماه</td><td><details className={styles.terms}><summary>مشاهده شرایط</summary><p>{faDisplay(p.interestTerms)}</p></details></td>{acceptanceAccess&&<td><Link className={styles.textLink} href={base+"/plan-acceptance/"+p.id}>بررسی و پذیرش <LeftArrow/></Link></td>}</tr>)}</tbody>
 </table></div>;
 const emptyPages={
    personnel:{title:"پرسنل",subtitle:"معرفی و بررسی وضعیت پرسنل سازمان",heading:"فهرست پرسنل",icon:"personnel",empty:"اطلاعات پرسنل هنوز در دسترس نیست."},
    cases:{title:"پرونده‌ها",subtitle:"پیگیری وضعیت درخواست‌ها و پرونده‌های سازمان",heading:"سوابق پرونده‌ها",icon:"cases",empty:"سوابق پرونده‌ها هنوز در دسترس نیست."},
    payments:{title:"دریافت و پرداخت",subtitle:"مرور وضعیت سوابق مالی سازمان",heading:"سوابق دریافت و پرداخت",icon:"payments",empty:"سوابق پرداخت‌ها هنوز در دسترس نیست."},
 } as const;
 return <Frame id={id} name={name} managerName={managerName} section={section}>
 {section==="overview"?<>
   <Header title="خانه" subtitle="خلاصه وضعیت و پیگیری عملیات سازمان" name={name} managerName={managerName}/>
   <section className={styles.hero} aria-label="خلاصه طرح‌های سازمان">
      <div className={styles.heroContent}><span className={styles.eyebrow}>نمای کلی سازمان</span><h2>{managerName?<>خوش آمدید، {managerName}</>:<>به پنل {organizationIdentityName(name)} خوش آمدید</>}</h2><p>طرح‌های بانکی قابل ارائه به سازمان را از اینجا بررسی کنید و شرایط هر طرح را ببینید.</p><Link className={styles.heroButton} href={base+"/bank-plans"}>مشاهده طرح‌های بانکی<LeftArrow/></Link></div>
      <div className={styles.heroCount}><span className={styles.heroCountIcon}><SidebarIcon name="plans"/></span><strong>{n(plans.length)}</strong><span>طرح قابل مشاهده در این صفحه</span>{r.plans.hasMore&&<small>طرح‌های بیشتری در صفحات بعدی وجود دارد</small>}</div>
   </section>
   <div className={styles.workGrid}>
     <section className={styles.surface}><div className={styles.sectionHeading}><div><span className={styles.sectionKicker}>طرح‌ها و تسهیلات</span><h2>طرح‌های بانکی سازمان</h2></div><Link className={styles.textLink} href={base+"/bank-plans"}>مشاهده همه <LeftArrow/></Link></div>
       {plans.length>0?<div className={styles.planList} role="list" aria-label="طرح‌های قابل مشاهده">
         {plans.slice(0,4).map((p,index)=><article role="listitem" key={p.id} className={styles.planItem}><span className={styles.planGlyph}><SidebarIcon name="plans"/></span><div className={styles.planCopy}><strong>{faDisplay(p.title)}</strong><span>{faDisplay(p.bankName)} · {n(p.termMonths)} ماه</span></div><span className={styles.versionPill}>نسخه {planVersionDisplay(p.version)}</span><Link className={styles.planAction} href={base+"/bank-plans#organization-plan-"+(index+1)} aria-label={"مشاهده "+faDisplay(p.title)}><LeftArrow/></Link></article>)}
       </div>:<EmptyState title="در این صفحه طرح مجاز ثبت نشده است." icon="plans" description="طرح‌های قابل مشاهده در این بخش قرار می‌گیرند."/>}
     </section>
     <section className={styles.surface} aria-labelledby="org-quick-links"><div className={styles.sectionHeading}><div><span className={styles.sectionKicker}>دسترسی سریع</span><h2 id="org-quick-links">مسیرهای پیگیری</h2></div></div><div className={styles.actionList}>
       {shortcuts.map(([route,title,note,icon])=><Link href={base+"/"+route} key={route} className={styles.actionRow} data-organization-quick={route}><span className={styles.quickIcon} aria-hidden="true"><SidebarIcon name={icon}/></span><span className={styles.quickCopy}><strong>{title}</strong><small>{note}</small></span><LeftArrow/></Link>)}
     </div></section>
   </div>
   <Surface title="آخرین وضعیت پرونده‌ها"><div className={styles.statusList}><div className={styles.statusRow}><span className={styles.quickIcon}><SidebarIcon name="cases"/></span><div><strong>پرونده‌های سازمان</strong><small>سوابق پرونده‌های این سازمان هنوز در دسترس نیست.</small></div><span className={styles.statusNeutral}>در دسترس نیست</span></div><div className={styles.statusRow}><span className={styles.quickIcon}><SidebarIcon name="personnel"/></span><div><strong>پرسنل سازمان</strong><small>{roster?"فهرست افراد مشمول قابل مدیریت است.":"اطلاعات پرسنل هنوز در دسترس نیست."}</small></div>{roster?<Link className={styles.textLink} href={base+"/personnel"}>مدیریت <LeftArrow/></Link>:<span className={styles.statusNeutral}>در دسترس نیست</span>}</div></div></Surface>
 </>:
 section==="personnel"&&roster?<>
   <Header title="پرسنل" subtitle="مدیریت افراد مشمول طرح‌های اختصاصی سازمان" name={name} managerName={managerName}/>
   {rosterResult&&<p role="status" className={rosterResult==="saved"?styles.rosterSuccess:styles.rosterError}>{rosterResult==="saved"?"تغییرات ثبت شد.":"عملیات انجام نشد. اطلاعات را بررسی کنید و دوباره تلاش کنید."}</p>}
   <Surface title="ثبت فرد مشمول">
      <p className={styles.note}>تنها افرادی که در فهرست ثبت شده‌اند و هویتشان در چارخونه تأیید شده است می‌توانند طرح‌های اختصاصی این سازمان را انتخاب کنند.</p>
      {roster.canAdd?<form action={base+"/personnel/actions"} method="post" className={styles.rosterForm}>
        <input type="hidden" name="action" value="add"/>
        <label>کد ملی <input name="nationalId" inputMode="numeric" autoComplete="off" maxLength={10} required dir="ltr" placeholder="کد ملی ۱۰ رقمی"/></label>
        <label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="true" required/> ثبت این فرد در فهرست افراد مشمول را تأیید می‌کنم.</label>
        <button className={styles.rosterPrimary} type="submit">ثبت فرد</button>
      </form>:<p className={styles.note} role="status">ثبت فرد در حال حاضر در دسترس نیست.</p>}
   </Surface>
   <Surface title="فهرست افراد مشمول">
     {roster.items.length===0?<EmptyState title="هنوز فردی در این صفحه ثبت نشده است." icon="personnel"/>:
       <div className={styles.tableWrap}><table className={styles.table} aria-label="افراد مشمول ثبت‌شده"><thead><tr><th>کد ملی</th><th>تاریخ ثبت</th><th>وضعیت</th><th>عملیات</th></tr></thead><tbody>
       {roster.items.map(item=><tr key={item.id}><td><strong dir="ltr">{faDisplay(item.maskedNationalId)}</strong></td><td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(item.addedAtUtc))}</td><td><span className={styles.statusPositive}>ثبت‌شده</span></td><td>
        <form action={base+"/personnel/actions"} method="post" className={styles.rosterRevoke}><input type="hidden" name="action" value="revoke"/><input type="hidden" name="memberId" value={item.id}/><label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="true" required/> تأیید لغو</label><button className={styles.rosterSecondary} type="submit">لغو معرفی</button></form>
       </td></tr>)}</tbody></table></div>}
     <nav className={styles.pagination} aria-label="صفحه‌بندی افراد مشمول">{page>1&&<Link href={base+"/personnel?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{roster.hasMore&&page<10000&&<Link href={base+"/personnel?page="+(page+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
     <p className={styles.note}>کد ملی به‌صورت پوشیده نمایش داده می‌شود. لغو معرفی فقط بر انتخاب‌های آینده اثر دارد و قرارداد پذیرفته‌شده را تغییر نمی‌دهد.</p>
   </Surface>
 </>:
 section==="bank-plans"?<>
   <Header title="طرح‌های بانکی" subtitle="طرح‌های منتشرشده و مجاز همین سازمان" name={name} managerName={managerName}/>
   <div className={styles.plansToolbar}><div><span className={styles.sectionKicker}>طرح‌های منتشرشده</span><strong>{n(plans.length)} طرح در این صفحه</strong></div><span className={styles.statusPositive}>قابل مشاهده</span></div>
   <Surface title="طرح‌های بانک برای سازمان">{table}
     <nav className={styles.pagination} aria-label="صفحه‌بندی طرح‌ها">{page>1&&<Link href={base+"/bank-plans?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{r.plans.hasMore&&page<10000&&<Link href={base+"/bank-plans?page="+(page+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
   </Surface>
 </>:
 section==="settings"?<>
   <Header title="تنظیمات" subtitle="مشخصات و دسترسی‌های سازمان" name={name} managerName={managerName}/>
   <div className={styles.settingsGrid}>
     <Surface title="مشخصات حساب">{managerName&&<Info label="نام و نام خانوادگی" value={managerName}/>}<Info label="نام سازمان" value={organizationIdentityName(name)}/><Info label="سمت" value="مدیر سازمان"/></Surface>
     <Surface title="دسترسی‌ها"><div className={styles.permissionRow}><span>مشاهده طرح‌های مجاز</span><span className={styles.statusPositive}>مجاز</span></div><div className={styles.permissionRow}><span>مدیریت افراد مشمول</span><span className={roster?styles.statusPositive:styles.statusNeutral}>{roster?"مجاز":"در دسترس نیست"}</span></div><div className={styles.permissionRow}><span>پرونده‌ها</span><span className={styles.statusNeutral}>در دسترس نیست</span></div><div className={styles.permissionRow}><span>سوابق مالی</span><span className={styles.statusNeutral}>در دسترس نیست</span></div></Surface>
   </div>
   <Surface title="مدیریت کارکنان">{staffAccess?<><p className={styles.note}>کارکنان و دسترسی‌های مجاز را مدیریت کنید.</p><Link className={styles.primaryLink} href={base+"/staff"}>مدیریت کارکنان <LeftArrow/></Link></>:<p className={styles.note} role="status">دسترسی مدیریت کارکنان هنوز فعال نشده است.</p>}</Surface>
 </>:
 (()=>{const current=emptyPages[section as keyof typeof emptyPages];return <><Header title={current.title} subtitle={current.subtitle} name={name} managerName={managerName}/><Surface title={current.heading}>{section==="personnel"&&staffAccess?<><p className={styles.note}>فهرست کارکنان معرفی‌شده و دسترسی‌های مجاز را در این بخش بررسی کنید.</p><Link className={styles.primaryLink} href={base+"/staff"}>مدیریت کارکنان <LeftArrow/></Link></>:<EmptyState title={current.empty} icon={current.icon}/>}</Surface></>;})()}
 </Frame>;
}
