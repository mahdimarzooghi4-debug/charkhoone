import Link from "next/link";
import {randomUUID} from "node:crypto";
import PersianDateField from "@/components/admin/PersianDateField";
import {readConfirmedPayments} from "@/lib/confirmedPaymentTransport";
import {ConfirmedPaymentHistory} from "@/components/partners/ConfirmedPaymentHistory";
import {readOrganizationPaymentEvidence} from "@/lib/organizationPaymentEvidence";
import {organizationStructuredWebEnabled} from "@/lib/structuredCollectionApi";
import { notFound, redirect } from "next/navigation";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";
import { isStaffNominationId } from "@/lib/partnerStaffNominations";
import { requestOrganizationOverview, requestAccessibleOrganizations } from "@/lib/organizationOverview";
import { faDisplay, organizationIdentityName, organizationManagerDisplayName, planVersionDisplay } from "@/lib/organizationPresentation";
import { organizationContext } from "./organizationContext";
import {scopedEmployeeRequest} from "./scopedEmployeeApi";
import { delegatedStaffRequest } from "./[id]/staff/staffApi";
import styles from "./organization-product.module.css";
import {memberPlansEnabled} from "@/lib/organizationMemberPlans";
import {readBeneficiaryRoster,accountLinkStatusLabel} from "@/lib/organizationBeneficiaryRoster";
import {BulkBeneficiaryForm} from "./BulkBeneficiaryForm";
import {requestOrganizationAcceptanceSummary} from "@/lib/organizationPlanAcceptance";
import {requestOrganizationCases} from "@/lib/organizationCases";
import {organizationCaseStateLabel,organizationContractStatusLabel,shareLabel} from "@/lib/organizationCaseConsentData";

const nav=[['overview','خانه','home'],['personnel','پرسنل','personnel'],['bank-plans','طرح‌های بانکی','plans'],['cases','پرونده‌ها','cases'],['payments','دریافت و پرداخت','payments'],['settings','تنظیمات','settings']] as const;
const n=(value:number)=>value.toLocaleString("fa-IR");

function LeftArrow(){
  return <svg className={styles.arrow} viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M15 5l-7 7 7 7" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"/></svg>;
}
export function OrganizationPortalFrame({children,id,name,managerName,section,employee=false}:{children:React.ReactNode;id?:string;name:string;managerName?:string|null;section:string;employee?:boolean}){
 const base=id?`/partner/organization/${id}`:null;
 return <div dir="rtl" className={styles.frame} data-organization-product="true">
   <main className={styles.main}>{children}</main>
   <aside className={styles.sidebar} aria-label="ناوبری پنل سازمان">
     <div className={styles.brand}><BrandLogo className={styles.logo} source="landing"/>
       <div className={styles.identity}><strong>{organizationIdentityName(name)}</strong>{managerName&&<span className={styles.managerName}>{managerName}</span>}<span>{base?(employee?"کارمند سازمان":"مدیر سازمان"):"پنل سازمانی چارخونه"}</span></div>
     </div>
     <nav className={styles.nav} aria-label="منوی سازمان">{base?(employee?[["employee","خانه","home"]] as const:nav).map(([key,label,icon])=><Link className={styles.navLink+(section===key?" "+styles.navActive:"")} href={base+"/"+key} key={key} aria-current={section===key?"page":undefined} data-organization-nav={key}><span>{label}</span><SidebarIcon name={icon as SidebarIconName}/></Link>):<Link href="/partner/organization" className={styles.navLink+" "+styles.navActive} aria-current="page"><span>سازمان من</span><SidebarIcon name="home"/></Link>}</nav>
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
 const rows=await requestAccessibleOrganizations(context);
 if(!rows){const employee=await scopedEmployeeRequest("organization",{type:"list",page:1});if(employee?.type!=="list")notFound();
  if(!employee.data.hasMore&&employee.data.items.length===1)redirect("/partner/organization/"+employee.data.items[0].partnerId+"/employee");
  return <OrganizationPortalFrame name="سازمان چارخونه" section="own" employee><Header title="سازمان من" subtitle="عضویت کارکنان" name="چارخونه"/><Surface title="ورود به سازمان">{employee.data.items.length===0?<EmptyState title="عضویت فعالی برای شما ثبت نشده است." icon="home"/>:employee.data.items.map(r=><Link key={r.partnerId} className={styles.quickCard+" "+styles.selectorCard} href={"/partner/organization/"+r.partnerId+"/employee"}><span className={styles.quickIcon}><SidebarIcon name="home"/></span><strong>{organizationIdentityName(r.name)}</strong><LeftArrow/></Link>)}</Surface></OrganizationPortalFrame>;
 }
 if(rows.length===1)redirect("/partner/organization/"+encodeURIComponent(rows[0].id)+"/overview");
 return <OrganizationPortalFrame name="سازمان چارخونه" section="own"><Header title="سازمان من" subtitle="سازمان دارای دسترسی فعال برای شما" name="چارخونه"/>
  <Surface title="ورود به سازمان">{rows.length===0?<EmptyState title="در حال حاضر دسترسی فعالی به سازمان ثبت نشده است." icon="home"/>:rows.map(r=><Link key={r.id} className={styles.quickCard+" "+styles.selectorCard} href={`/partner/organization/${r.id}/overview`}><span className={styles.quickIcon}><SidebarIcon name="home"/></span><span className={styles.quickCopy}><strong>{organizationIdentityName(r.name)}</strong><small>ورود به پنل</small></span><LeftArrow/></Link>)}</Surface>
 </OrganizationPortalFrame>;
}
export async function OrganizationPanel({id,section,page,rosterResult,bulkCounts,paymentBankPage=1,confirmedPage=1,paymentResult,recordedId,requestId,memberId}:{id:string;section:string;page:number;rosterResult?:"saved"|"error"|"bulkSaved";bulkCounts?:{added:number;existing:number;duplicates:number};paymentBankPage?:number;confirmedPage?:number;paymentResult?:"recorded"|"error";recordedId?:string;requestId?:string;memberId?:string}){
 if(!isStaffNominationId(id)||!nav.some(x=>x[0]===section)||memberId!==undefined&&(section!=="cases"||!isStaffNominationId(memberId)))notFound();
 const context=await organizationContext();
 const r=await requestOrganizationOverview(context,id,section==="bank-plans"?page:1);if(!r)notFound();
 // Read display-only claims after this exact manager-authorized API request
 // succeeded. Do not use display claims for authorization or expose a token.
 const managerName=organizationManagerDisplayName(context.authorization);
 const base=`/partner/organization/${id}`,name=r.organization.name,plans=r.plans.items;
 const staffResult=section==="settings"||section==="personnel"?await delegatedStaffRequest("organization",id,{type:"workspace",page:1}):null;
 const staffAccess=staffResult?.type==="workspace"?staffResult.workspace:null;
 const acceptanceSummary=section==="bank-plans"?await requestOrganizationAcceptanceSummary(context,id,page,plans.map(p=>p.id)):null;
 const acceptanceAccess=acceptanceSummary!==null;
 const roster=section==="personnel"||section==="overview"||section==="settings"?await readBeneficiaryRoster(context,id,section==="personnel"?page:1):null;
 const cases=section==="cases"||section==="overview"||section==="settings"||section==="personnel"?await requestOrganizationCases(context,id,section==="cases"?page:1,false,undefined,memberId):null;
 const casesUrl=(p:number)=>base+"/cases?"+new URLSearchParams({page:String(p),...(memberId?{memberId}:{})}).toString();
 const casesExport=base+"/cases/export"+(memberId?"?"+new URLSearchParams({memberId}).toString():"");
 const evidence=section==="payments"||section==="settings"?await readOrganizationPaymentEvidence(context,id,section==="payments"?page:1,section==="payments"?paymentBankPage:1):null;
 const confirmed=section==="payments"||section==="settings"?await readConfirmedPayments(context,"organization",id,section==="settings"?1:confirmedPage):null;
 const paymentOrigin=process.env.CHARKHOONE_ORGANIZATION_PAYMENT_EVIDENCE_ORIGIN;
 let allowPaymentSubmit=false;
 try{const u=new URL(paymentOrigin??"");allowPaymentSubmit=!!evidence&&u.protocol==="https:"&&u.origin===paymentOrigin;}catch{/* Unavailable */}
 const evidenceDate=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(value));
 const paymentPageUrl=(p:number,bp:number,cp=confirmedPage)=>base+"/payments?"+new URLSearchParams({page:String(p),bankPage:String(bp),confirmedPage:String(cp),...(requestId?{requestId}:{})}).toString();
 const shortcuts=[
   ['bank-plans','طرح‌های بانکی','شرایط طرح‌های مجاز سازمان','plans'],
   ['personnel','پرسنل سازمان','معرفی و وضعیت پرسنل','personnel'],
   ['cases','پرونده‌ها','پیگیری وضعیت درخواست‌ها','cases'],
   ['payments','دریافت و پرداخت','مرور وضعیت سوابق مالی','payments'],
 ] as const;
 const table=plans.length===0?<EmptyState title="در این صفحه طرح مجاز ثبت نشده است." icon="plans"/>:
 <div className={styles.tableWrap}><table className={styles.table} aria-label="طرح‌های بانکی منتشرشده سازمان">
   <colgroup><col className={styles.bankCol}/><col className={styles.titleCol}/><col className={styles.versionCol}/><col className={styles.termCol}/><col className={styles.termsCol}/>{acceptanceAccess&&<col/>}</colgroup>
   <thead><tr><th scope="col">بانک</th><th scope="col">نام طرح</th><th scope="col">نسخه</th><th scope="col">مدت</th><th scope="col">شرایط سود</th>{acceptanceAccess&&<th scope="col">وضعیت پذیرش</th>}</tr></thead>
   <tbody>{plans.map((p,index)=><tr key={p.id} id={"organization-plan-"+(index+1)}><td>{faDisplay(p.bankName)}</td><td><strong>{faDisplay(p.title)}</strong></td><td>{planVersionDisplay(p.version)}</td><td>{n(p.termMonths)} ماه</td><td><details className={styles.terms}><summary>مشاهده شرایط</summary><p>{faDisplay(p.interestTerms)}</p></details></td>{acceptanceSummary&&<td>{acceptanceSummary.get(p.id)===null?<p>پذیرش ثبت نشده</p>:<p><span className={styles.statusPositive}>پذیرفته‌شده</span> · سهم سازمان {shareLabel(acceptanceSummary.get(p.id)!)}</p>}<Link className={styles.textLink} href={base+"/plan-acceptance/"+p.id}>{acceptanceSummary.get(p.id)===null?"بررسی و پذیرش":"مشاهده پذیرش"} <LeftArrow/></Link></td>}</tr>)}</tbody>
 </table></div>;
 const emptyPages={
    personnel:{title:"پرسنل",subtitle:"معرفی و بررسی وضعیت پرسنل سازمان",heading:"فهرست پرسنل",icon:"personnel",empty:"اطلاعات پرسنل هنوز در دسترس نیست."},
    cases:{title:"پرونده‌ها",subtitle:"پیگیری وضعیت درخواست‌ها و پرونده‌های سازمان",heading:"سوابق پرونده‌ها",icon:"cases",empty:"سوابق پرونده‌ها هنوز در دسترس نیست."},
    payments:{title:"دریافت و پرداخت",subtitle:"مرور وضعیت سوابق مالی سازمان",heading:"سوابق دریافت و پرداخت",icon:"payments",empty:"سوابق پرداخت‌ها هنوز در دسترس نیست."},
 } as const;
 return <OrganizationPortalFrame id={id} name={name} managerName={managerName} section={section}>
 {section==="overview"?<>
   <Header title="خانه" subtitle="خلاصه وضعیت و پیگیری عملیات سازمان" name={name} managerName={managerName}/>
   <section className={styles.hero} aria-label="خلاصه طرح‌های سازمان">
      <div className={styles.heroContent}><span className={styles.eyebrow}>میز کار سازمان</span><h2>مدیریت طرح‌ها و درخواست‌های سازمان</h2><p>طرح‌های بانکی قابل ارائه به سازمان را از اینجا بررسی کنید و شرایط هر طرح را ببینید.</p><Link className={styles.heroButton} href={base+"/bank-plans"}>مشاهده طرح‌های بانکی<LeftArrow/></Link></div>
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
   <Surface title="آخرین وضعیت پرونده‌ها"><div className={styles.statusList}><div className={styles.statusRow}><span className={styles.quickIcon}><SidebarIcon name="cases"/></span><div><strong>پرونده‌های سازمان</strong><small>{cases?"درخواست‌های سازمانی ثبت‌شده با رضایت افراد قابل پیگیری است.":"سوابق پرونده‌های این سازمان هنوز در دسترس نیست."}</small></div>{cases?<Link className={styles.textLink} href={base+"/cases"}>مشاهده <LeftArrow/></Link>:<span className={styles.statusNeutral}>در دسترس نیست</span>}</div><div className={styles.statusRow}><span className={styles.quickIcon}><SidebarIcon name="personnel"/></span><div><strong>پرسنل سازمان</strong><small>{roster?"فهرست افراد مشمول قابل مدیریت است.":"اطلاعات پرسنل هنوز در دسترس نیست."}</small></div>{roster?<Link className={styles.textLink} href={base+"/personnel"}>مدیریت <LeftArrow/></Link>:<span className={styles.statusNeutral}>در دسترس نیست</span>}</div></div></Surface>
 </>:
 section==="personnel"&&roster?<>
   <Header title="پرسنل" subtitle="مدیریت افراد مشمول طرح‌های اختصاصی سازمان" name={name} managerName={managerName}/>
   {rosterResult&&<p role="status" className={rosterResult!=="error"?styles.rosterSuccess:styles.rosterError}>{rosterResult==="bulkSaved"&&bulkCounts?("ثبت گروهی: "+n(bulkCounts.added)+" جدید، "+n(bulkCounts.existing)+" قبلاً ثبت‌شده، "+n(bulkCounts.duplicates)+" تکراری در فایل."):rosterResult==="saved"||rosterResult==="bulkSaved"?"تغییرات ثبت شد.":"عملیات انجام نشد. اطلاعات را بررسی کنید و دوباره تلاش کنید."}</p>}
   <Surface title="ثبت فرد مشمول">
      <p className={styles.note}>تنها افرادی که در فهرست ثبت شده‌اند و هویتشان در چارخونه تأیید شده است می‌توانند طرح‌های اختصاصی این سازمان را انتخاب کنند.</p>
      {roster.canAdd?<form action={base+"/personnel/actions"} method="post" className={styles.rosterForm+" "+styles.rosterSingle}>
        <input type="hidden" name="action" value="add"/>
        <label>نام <input name="firstName" required maxLength={80}/></label><label>نام خانوادگی <input name="lastName" required maxLength={80}/></label><label>کد ملی <input name="nationalId" inputMode="numeric" autoComplete="off" maxLength={10} required dir="ltr" placeholder="کد ملی ۱۰ رقمی"/></label><label>شماره موبایل <input name="mobile" inputMode="tel" autoComplete="off" maxLength={14} required dir="ltr" placeholder="۰۹…"/></label>
        <label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="true" required/> ثبت این فرد در فهرست افراد مشمول را تأیید می‌کنم.</label>
        <button className={styles.rosterPrimary} type="submit">ثبت فرد</button>
      </form>:<p className={styles.note} role="status">ثبت فرد در حال حاضر در دسترس نیست.</p>}
   </Surface>
   {roster.canAdd&&<Surface title="ثبت گروهی افراد مشمول"><BulkBeneficiaryForm action={base+"/personnel/actions"}/></Surface>}
   <Surface title="فهرست افراد مشمول" action={<div className={styles.assignmentActions}>{memberPlansEnabled()&&<Link className={styles.rosterPrimary} href={base+"/personnel/member-plans"}>تخصیص طرح گروهی</Link>}<a className={styles.rosterSecondary} href={base+"/personnel/export"} download>دریافت خروجی اکسل</a></div>}>
     {roster.items.length===0?<EmptyState title="هنوز فردی در این صفحه ثبت نشده است." icon="personnel"/>:
       <div className={styles.tableWrap}><table className={styles.table} aria-label="افراد مشمول ثبت‌شده"><thead><tr><th>نام و نام خانوادگی</th><th>کد ملی</th><th>موبایل</th><th>تاریخ ثبت</th><th>وضعیت معرفی</th><th>ارتباط حساب</th><th>عملیات</th></tr></thead><tbody>
       {roster.items.map(item=><tr key={item.id}><td>{item.firstName&&item.lastName?item.firstName+" "+item.lastName:"نام ثبت نشده"}</td><td><strong dir="ltr">{faDisplay(item.maskedNationalId)}</strong></td><td dir="ltr">{item.maskedMobile?faDisplay(item.maskedMobile):"ثبت نشده"}</td><td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(item.addedAtUtc))}</td><td><span className={styles.statusPositive}>{item.maskedMobile?"معرفی‌شده":"اطلاعات نیازمند تکمیل"}</span></td><td>{accountLinkStatusLabel(item.accountLinkStatus)}</td><td>
        {memberPlansEnabled()&&<Link className={styles.textLink} href={base+"/personnel/member-plans?member="+item.id}>تخصیص طرح <LeftArrow/></Link>}{cases&&<Link className={styles.textLink} href={base+"/cases?"+new URLSearchParams({memberId:item.id}).toString()}>مشاهده پرونده‌های فرد <LeftArrow/></Link>}
        {roster.canAdd&&!item.maskedMobile&&<details className={styles.terms}><summary>تکمیل اطلاعات</summary><form action={base+"/personnel/actions"} method="post" className={styles.rosterForm}><input type="hidden" name="action" value="complete"/><input type="hidden" name="memberId" value={item.id}/><label>نام <input name="firstName" required maxLength={80} defaultValue={item.firstName??""}/></label><label>نام خانوادگی <input name="lastName" required maxLength={80} defaultValue={item.lastName??""}/></label><label>کد ملی <input name="nationalId" required inputMode="numeric" maxLength={10} dir="ltr" autoComplete="off"/></label><label>موبایل <input name="mobile" required inputMode="tel" maxLength={14} dir="ltr" autoComplete="off"/></label><label className={styles.rosterCheck}><input name="confirm" type="checkbox" value="true" required/>تکمیل اطلاعات همین فرد را تأیید می‌کنم.</label><button className={styles.rosterPrimary} type="submit">ذخیره اطلاعات</button></form></details>}
        <form action={base+"/personnel/actions"} method="post" className={styles.rosterRevoke}><input type="hidden" name="action" value="revoke"/><input type="hidden" name="memberId" value={item.id}/><label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="true" required/> تأیید لغو</label><button className={styles.rosterSecondary} type="submit">لغو معرفی</button></form>
       </td></tr>)}</tbody></table></div>}
     <nav className={styles.pagination} aria-label="صفحه‌بندی افراد مشمول">{page>1&&<Link href={base+"/personnel?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{roster.hasMore&&page<10000&&<Link href={base+"/personnel?page="+(page+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
     <p className={styles.note}>کد ملی و موبایل به‌صورت پوشیده نمایش داده می‌شوند. وضعیت ارتباط حساب فقط پس از تطبیق هویت و رضایت خود فرد قابل مشاهده است. نبود تأیید به معنی نبود حساب نیست. لغو معرفی فقط بر انتخاب‌های آینده اثر دارد و قرارداد پذیرفته‌شده را تغییر نمی‌دهد.</p>
   </Surface>
 </>:
 section==="bank-plans"?<>
   <Header title="طرح‌های بانکی" subtitle="طرح‌های منتشرشده و مجاز همین سازمان" name={name} managerName={managerName}/>
   <div className={styles.plansToolbar}><div><span className={styles.sectionKicker}>طرح‌های منتشرشده</span><strong>{n(plans.length)} طرح در این صفحه</strong></div><span className={styles.statusPositive}>قابل مشاهده</span></div>
   <Surface title="طرح‌های بانک برای سازمان" action={<a className={styles.rosterSecondary} href={base+"/reports/organization-plans"}>دریافت خروجی اکسل</a>}>{table}
     <nav className={styles.pagination} aria-label="صفحه‌بندی طرح‌ها">{page>1&&<Link href={base+"/bank-plans?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{r.plans.hasMore&&page<10000&&<Link href={base+"/bank-plans?page="+(page+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
   </Surface>
 </>:
 section==="cases"&&cases?<>
  <Header title="پرونده‌ها" subtitle="درخواست‌های سازمانی دارای رضایت ثبت‌شده" name={name} managerName={managerName}/>
  <Surface title={memberId?"درخواست‌های فرد انتخاب‌شده":"درخواست‌های سازمان"} action={<a className={styles.rosterSecondary} href={casesExport} download>دریافت خروجی اکسل</a>}>
   {memberId&&<Link className={styles.textLink} href={base+"/cases"}>نمایش همه درخواست‌های سازمان <LeftArrow/></Link>}
   <p className={styles.note}>سهم‌های نمایش‌داده‌شده از رضایت و پذیرش دقیق طرح گرفته شده‌اند؛ مبلغ قطعی، تأیید وام یا مجوز پرداخت نیستند.</p>
   {cases.items.length===0?<EmptyState title="هنوز درخواست سازمانی دارای رضایت ثبت نشده است." icon="cases"/>:<div className={styles.tableWrap}><table className={styles.table} aria-label="پرونده‌های دارای رضایت سازمان"><thead><tr><th>نام و نام خانوادگی</th><th>طرح بانکی</th><th>بانک</th><th>سهم سازمان</th><th>سهم مستأجر</th><th>تاریخ ثبت</th><th>وضعیت</th><th>وضعیت قرارداد مرتبط</th>{organizationStructuredWebEnabled()&&<th>پرداخت ماهانه</th>}</tr></thead><tbody>{cases.items.map(x=><tr key={x.id}><td>{x.firstName&&x.lastName?x.firstName+" "+x.lastName:"نام ثبت نشده"}</td><td>{x.title}</td><td>{x.bankName}</td><td>{shareLabel(x.organizationShareBps)}</td><td>{shareLabel(x.tenantShareBps)}</td><td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(x.consentedAtUtc))}</td><td>{organizationCaseStateLabel(x.caseState)}</td><td>{organizationContractStatusLabel(x.contractStatus)}</td>{organizationStructuredWebEnabled()&&<td>{x.caseState==="ContractLinked"?<Link className={styles.textLink} href={base+"/cases/"+x.id+"/collections"}>برنامه پرداخت ‹</Link>:"—"}</td>}</tr>)}</tbody></table></div>}
   <nav className={styles.pagination} aria-label="صفحه‌بندی پرونده‌های سازمان">{page>1&&<Link href={casesUrl(page-1)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{cases.hasMore&&page<10000&&<Link href={casesUrl(page+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
  </Surface>
 </>:
 section==="payments"?<>
   <Header title="دریافت و پرداخت" subtitle="سوابق تأییدشده و مستندات در انتظار بررسی مالی" name={name} managerName={managerName}/>
   {paymentResult==="recorded"&&evidence?.items.some(row=>row.id===recordedId)&&<p role="status" className={styles.rosterSuccess}>مستند پرداخت ثبت شد؛ در انتظار بررسی مالی.</p>}
   {paymentResult==="error"&&<p role="alert" className={styles.rosterError}>ثبت مستند تأیید نشد. اطلاعات رسید را بررسی و دوباره تلاش کنید.</p>}
   <ConfirmedPaymentHistory data={confirmed} scope="organization" href={p=>paymentPageUrl(page,paymentBankPage,p)} exportHref={base+"/reports/organization-confirmed-payments"}/>
   <Surface title="ثبت مستند پرداخت سازمان">
      <p className={styles.note}>می‌توانید رسید پرداخت انجام‌شده را برای بررسی مالی ثبت کنید؛ این رسید به معنی تأیید پرداخت یا تسویه پرونده نیست.</p>
      {!evidence||!allowPaymentSubmit?<EmptyState title="دسترسی ثبت پرداخت در حال حاضر فعال نیست." icon="payments"/>:
       <>
        <form action={base+"/payments/actions"} method="post" encType="multipart/form-data" className={styles.evidenceForm}>
          <input type="hidden" name="id" value={requestId??randomUUID()}/>
          <label>بانک صادرکننده رسید<select name="issuerBankId" required defaultValue=""><option value="" disabled>انتخاب بانک</option>{evidence.banks.map(b=><option key={b.id} value={b.id}>{faDisplay(b.name)}</option>)}</select></label>
          <nav className={styles.pagination} aria-label="صفحات بانک صادرکننده">{paymentBankPage>1&&<Link href={paymentPageUrl(page,paymentBankPage-1)}>صفحه قبل</Link>}<span>صفحه {n(paymentBankPage)}</span>{evidence.banksHaveMore&&<Link href={paymentPageUrl(page,paymentBankPage+1)}>صفحه بعد <LeftArrow/></Link>}</nav>
          <label>مبلغ به ریال<input name="amountRial" dir="ltr" inputMode="numeric" maxLength={20} required placeholder="مبلغ دقیق رسید"/></label>
          <label>شماره مرجع بانکی<input name="bankReference" dir="ltr" maxLength={120} required/></label>
          <PersianDateField label="تاریخ و زمان پرداخت (شمسی، وقت تهران)" name="paidAtLocal" required withTime/>
          <label>روش پرداخت<select name="method" required defaultValue="transfer"><option value="transfer">واریز بانکی</option><option value="paya">پایا</option><option value="satna">ساتنا</option><option value="cash">نقدی (با سند بانکی)</option></select></label>
          <label>شرح پرداخت<input name="reason" maxLength={900} required placeholder="علت و شرح مستند پرداخت"/></label>
          <label>تصویر یا فایل رسید (حداکثر ۲ مگابایت)<input name="receipt" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" required/></label>
          <label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="true" required/> تأیید می‌کنم این رسید مربوط به پرداخت انجام‌شده همین سازمان است.</label>
          <button type="submit" className={styles.rosterPrimary} disabled={!evidence.banks.length}>ثبت مستند پرداخت</button>
        </form>
       </>}
   </Surface>
   <Surface title="مستندات پرداخت سازمان" action={evidence?<a className={styles.rosterSecondary} href={base+"/reports/organization-evidence"}>دریافت خروجی اکسل</a>:null}>
    {!evidence?<EmptyState title="سوابق مستندات در انتظار بررسی در دسترس نیست." icon="payments"/>:!evidence.items.length?<EmptyState title="هنوز مستندی در این صفحه ثبت نشده است." icon="payments"/>:<div className={styles.tableWrap}><table className={styles.table}><thead><tr><th>مبلغ (ریال)</th><th>بانک صادرکننده</th><th>شماره مرجع بانکی</th><th>تاریخ پرداخت</th><th>وضعیت</th></tr></thead><tbody>{evidence.items.map(row=><tr key={row.id}><td>{BigInt(row.amountRial).toLocaleString("fa-IR")}</td><td>{faDisplay(row.issuerName)}</td><td><bdi>{faDisplay(row.bankReference)}</bdi></td><td>{evidenceDate(row.paidAtUtc)}</td><td>در انتظار بررسی مالی</td></tr>)}</tbody></table></div>}
    {evidence&&<nav className={styles.pagination} aria-label="صفحات مستندات">{page>1&&<Link href={paymentPageUrl(page-1,paymentBankPage)}>صفحه قبل</Link>}<span>صفحه {n(page)}</span>{evidence.hasMore&&<Link href={paymentPageUrl(page+1,paymentBankPage)}>صفحه بعد <LeftArrow/></Link>}</nav>}
   </Surface>
 </>:
 section==="settings"?<>
   <Header title="تنظیمات" subtitle="مشخصات و دسترسی‌های سازمان" name={name} managerName={managerName}/>
   <div className={styles.settingsGrid}>
     <Surface title="مشخصات حساب">{managerName&&<Info label="نام و نام خانوادگی" value={managerName}/>}<Info label="نام سازمان" value={organizationIdentityName(name)}/><Info label="سمت" value="مدیر سازمان"/></Surface>
     <Surface title="دسترسی‌ها"><div className={styles.permissionRow}><span>مشاهده طرح‌های مجاز</span><span className={styles.statusPositive}>مجاز</span></div><div className={styles.permissionRow}><span>مدیریت افراد مشمول</span><span className={roster?styles.statusPositive:styles.statusNeutral}>{roster?"مجاز":"در دسترس نیست"}</span></div><div className={styles.permissionRow}><span>پرونده‌ها</span><span className={cases?styles.statusPositive:styles.statusNeutral}>{cases?"مجاز":"در دسترس نیست"}</span></div><div className={styles.permissionRow}><span>ثبت مستند پرداخت</span><span className={evidence?styles.statusPositive:styles.statusNeutral}>{evidence?"مجاز":"در دسترس نیست"}</span></div><div className={styles.permissionRow}><span>سوابق پرداخت تأییدشده</span><span className={confirmed?styles.statusPositive:styles.statusNeutral}>{confirmed?"مجاز":"در دسترس نیست"}</span></div></Surface>
   </div>
   <Surface title="مدیریت کارکنان">{staffAccess?<><p className={styles.note}>کارکنان و دسترسی‌های مجاز را مدیریت کنید.</p><Link className={styles.primaryLink} href={base+"/staff"}>مدیریت کارکنان <LeftArrow/></Link></>:<p className={styles.note} role="status">دسترسی مدیریت کارکنان هنوز فعال نشده است.</p>}</Surface>
 </>:
 (()=>{const current=emptyPages[section as keyof typeof emptyPages];return <><Header title={current.title} subtitle={current.subtitle} name={name} managerName={managerName}/><Surface title={current.heading}>{section==="personnel"&&staffAccess?<><p className={styles.note}>فهرست کارکنان معرفی‌شده و دسترسی‌های مجاز را در این بخش بررسی کنید.</p><Link className={styles.primaryLink} href={base+"/staff"}>مدیریت کارکنان <LeftArrow/></Link></>:<EmptyState title={current.empty} icon={current.icon}/>}</Surface></>;})()}
 </OrganizationPortalFrame>;
}
