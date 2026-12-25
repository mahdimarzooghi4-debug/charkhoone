import Link from "next/link";
import { notFound } from "next/navigation";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";
import { isStaffNominationId,staffNominationPage } from "@/lib/partnerStaffNominations";
import { requestOrganizationOverview, requestAccessibleOrganizations } from "@/lib/organizationOverview";
import { organizationContext } from "./organizationContext";
import "../../organization/organization.css";
import "../../organization/bank-plans.css";
import "../../organization/settings.css";
const nav=[['overview','خانه','home'],['personnel','پرسنل','personnel'],['bank-plans','طرح‌های بانکی','plans'],['cases','پرونده‌ها','cases'],['payments','پرداخت‌ها','payments'],['settings','تنظیمات','settings']] as const;
function Frame({children,id,name,section}:{children:React.ReactNode;id?:string;name:string;section:string}){
 const base=id?`/partner/organization/${id}`:null;
 return <div dir="rtl" className="org-shell"><main className="org-shell__main">{children}</main><aside className="org-sidebar" aria-label="ناوبری پنل سازمان">
 <div className="org-sidebar__brand"><BrandLogo className="org-sidebar__logo" source="hub"/><div className="org-sidebar__identity"><strong>{name}</strong><span>پنل سازمانی چارخونه</span></div></div>
 <nav className="org-sidebar__nav">{base?nav.map(([key,label,icon])=><Link className={`org-sidebar__link${section===key?" org-sidebar__link--active":""}`} href={base+"/"+key} key={key} aria-current={section===key?"page":undefined}><span>{label}</span><SidebarIcon name={icon as SidebarIconName}/></Link>):<Link href="/partner/organization" className="org-sidebar__link org-sidebar__link--active"><span>سازمان من</span><SidebarIcon name="home"/></Link>}</nav>
 {process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true"&&<a href="/organization-auth/sign_out?rd=/" className="org-sidebar__link org-sidebar__logout"><span>خروج از حساب</span><SidebarIcon name="logout"/></a>}</aside></div>;
}
export async function OrganizationSelector(){
 const rows=await requestAccessibleOrganizations(await organizationContext());if(!rows)notFound();
 return <Frame name="سازمان چارخونه" section="own"><div className="org-dashboard"><header className="org-dashboard__header"><div className="org-dashboard__copy"><h1>سازمان من</h1><p>سازمان دارای دسترسی فعال برای شما</p></div></header><article className="org-panel">{rows.length===0?<p role="status">در حال حاضر دسترسی فعالی به سازمان ثبت نشده است.</p>:rows.map(r=><Link key={r.id} className="org-action-button org-action-button--primary" href={`/partner/organization/${r.id}/overview`}>{r.name} · ورود به پنل</Link>)}</article></div></Frame>;
}
export async function OrganizationPanel({id,section,page}:{id:string;section:string;page:number}){
 if(!isStaffNominationId(id)||!nav.some(x=>x[0]===section))notFound();
 const r=await requestOrganizationOverview(await organizationContext(),id,section==="bank-plans"?page:1);if(!r)notFound();
 const base=`/partner/organization/${id}`;
 const shortcuts=[['پرسنل بدون طرح','اطلاعات پرسنل هنوز در دسترس نیست.','مشاهده پرسنل بدون طرح','personnel','warning'],['بررسی پرونده‌ها','وضعیت پرونده‌های سازمان را پیگیری کنید.','مشاهده پرونده‌ها','cases','warning'],['وضعیت پرداخت‌ها','سوابق مالی سازمان را پیگیری کنید.','مشاهده پرداخت‌ها','payments','primary']] as const;
 return <Frame id={id} name={r.organization.name} section={section}>
 {section==="overview"?<div className="org-dashboard"><header className="org-dashboard__header"><div className="org-dashboard__copy"><h1>خانه</h1><p>کارهای موردنیاز و آخرین وضعیت پرونده‌ها</p></div><div className="org-dashboard__actions"><Link className="org-action-button org-action-button--primary" href={base+"/personnel"}>مسیر معرفی فرد</Link><Link className="org-action-button org-action-button--surface" href={base+"/bank-plans"}>مشاهده طرح‌ها</Link></div></header>
 <section className="org-two-column"><article className="org-panel"><div className="org-section-heading"><h2>مسیرهای پیگیری</h2><p>به بخش موردنظر بروید.</p></div><div className="org-action-list">{shortcuts.map(([title,note,label,route,tone])=><div key={route} className="org-action-row"><div className="org-action-row__copy"><strong>{title}</strong><span>{note}</span></div><Link href={base+"/"+route} className={`org-pill org-pill--${tone}`}>{label}</Link></div>)}</div></article><article className="org-panel"><div className="org-section-heading"><h2>آخرین وضعیت پرونده‌ها</h2><p>سوابق پرونده‌های این سازمان</p></div><div className="org-action-list"><div className="org-action-row" role="status"><div className="org-action-row__copy"><strong>سوابق پرونده‌های این سازمان هنوز در دسترس نیست.</strong></div></div></div></article></section></div>:
 section==="bank-plans"?<section className="org-bank-plans"><header className="org-bank-plans__header"><div className="org-bank-plans__title"><h1>طرح‌های بانکی</h1><p>طرح‌های منتشرشده و مجاز همین سازمان</p></div></header><div className="org-bank-plans-table-wrap"><table className="org-bank-plans-table"><thead><tr><th>بانک</th><th>طرح</th><th>نسخه</th><th>مدت</th><th>شرایط سود</th></tr></thead><tbody>{r.plans.items.map(p=><tr key={p.id}><td>{p.bankName}</td><td>{p.title}</td><td>{p.version}</td><td>{p.termMonths.toLocaleString("fa-IR")} ماه</td><td>{p.interestTerms}</td></tr>)}{r.plans.items.length===0&&<tr><td colSpan={5}>در این صفحه طرح مجاز ثبت نشده است.</td></tr>}</tbody></table><footer className="org-bank-plans-table__footer"><span>صفحه {page.toLocaleString("fa-IR")}</span><nav className="org-pagination" aria-label="صفحه‌بندی طرح‌ها">{page>1&&<Link href={base+"/bank-plans?page="+(page-1)}>قبلی</Link>}{r.plans.hasMore&&page<10000&&<Link href={base+"/bank-plans?page="+(page+1)}>بعدی</Link>}</nav></footer></div></section>:
 <section className="org-settings"><header className="org-settings__header"><h1>{nav.find(x=>x[0]===section)?.[1]}</h1></header><article className="org-settings-card">{section==="settings"?<><h2>اطلاعات سازمان</h2><div className="org-settings-info-grid"><div className="org-settings-info"><span>نام سازمان</span><strong>{r.organization.name}</strong></div><div className="org-settings-info"><span>کد سازمان</span><strong>{r.organization.partnerCode.toLocaleString("fa-IR",{useGrouping:false})}</strong></div></div>{process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED==="true"&&<Link className="org-action-button org-action-button--surface" href={base+"/staff"}>کاربران داخلی سازمان</Link>}</>:<p role="status">{section==="personnel"?"معرفی افراد و پرسنل سازمان هنوز فعال نیست.":section==="cases"?"سوابق پرونده‌ها هنوز در دسترس نیست.":"سوابق پرداخت‌ها هنوز در دسترس نیست."}</p>}</article></section>}
 </Frame>;
}
