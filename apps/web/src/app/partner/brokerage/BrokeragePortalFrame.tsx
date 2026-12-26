import Link from "next/link";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";
import type { OwnBrokerage } from "@/lib/brokeragePortalData";
import { brokerageDisplayText } from "@/lib/brokerageDisplay";
import { brokerageOperatorName } from "./portalApi";

type Section="own"|"home"|"cases"|"agreements"|"receive-transfer"|"settings";
export function LeftArrow(){return <svg aria-hidden="true" className="brokerage-left-arrow" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M15 5l-7 7 7 7"/></svg>;}
export async function BrokeragePortalFrame({children,partner,active="own"}:{children:React.ReactNode;partner?:OwnBrokerage;agreements?:boolean;active?:Section}) {
  const base=partner?`/partner/brokerage/${partner.brokerageId}`:null;
  // A partner is supplied only after the scoped API has authorized the exact manager.
  const managerName=partner?await brokerageOperatorName():null;
  const items:{label:string;href:string;icon:SidebarIconName;section:Section}[]=base?[
    {label:"خانه",href:base,icon:"home",section:"home"},
    {label:"پرونده‌ها",href:base+"/cases",icon:"personnel",section:"cases"},
    {label:"منابع و سود",href:base+"/agreements",icon:"plans",section:"agreements"},
    {label:"دریافت و انتقال",href:base+"/receive-transfer",icon:"cases",section:"receive-transfer"},
    {label:"تنظیمات",href:base+"/settings",icon:"settings",section:"settings"},
  ]:[{label:"کارگزاری‌های من",href:"/partner/brokerage",icon:"home",section:"own"}];
  return <div className="brokerage-shell brokerage-live">
    <main className="brokerage-shell__main"><section className="brokerage-dashboard">{children}</section></main>
    <aside className="brokerage-sidebar" aria-label="ناوبری پنل کارگزاری">
      <div className="brokerage-sidebar__brand"><BrandLogo source="hub" className="brokerage-sidebar__logo"/>
        <div className="brokerage-sidebar__identity"><strong>{partner?brokerageDisplayText(partner.name,"کارگزاری"):"کارگزاری چارخونه"}</strong>{managerName&&<span className="brokerage-manager-name">{managerName}</span>}<span>{partner?"مدیر کارگزاری":"پنل کارگزاری"}</span></div>
      </div>
      <nav className="brokerage-sidebar__nav">{items.map(item=><Link key={item.label} href={item.href} className={`brokerage-sidebar__link${item.section===active?" brokerage-sidebar__link--active":""}`} aria-current={item.section===active?"page":undefined}><span>{item.label}</span><SidebarIcon name={item.icon}/></Link>)}</nav>
      {process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true"&&<a href="/brokerage-auth/sign_out?rd=/" className="brokerage-sidebar__link brokerage-sidebar__logout"><span>خروج از حساب</span><SidebarIcon name="logout"/></a>}
    </aside>
  </div>;
}
export function PortalHeading({title,description,identity}:{title:string;description:string;identity?:string}) {
  return <header className="brokerage-dashboard__header">{identity&&<div className="brokerage-operator"><span className="brokerage-operator__avatar brokerage-operator__avatar--generic" aria-hidden="true"><img src="/brand/dashboard-nav-user.svg" width={22} height={22} alt=""/></span><div className="brokerage-operator__copy"><strong>{brokerageDisplayText(identity,"کارگزاری")}</strong><span>مدیر کارگزاری</span></div></div>}<div className="brokerage-dashboard__copy"><p className="brokerage-live-eyebrow">پنل کارگزاری / {title}</p><h1>{title}</h1><p>{description}</p></div></header>;
}
export function PortalPager({base,page,hasMore}:{base:string;page:number;hasMore:boolean}) {
  return <nav aria-label="صفحه‌بندی" className="brokerage-live-pager">
    {page>1&&<Link href={`${base}?page=${page-1}`}>صفحه قبل</Link>}
    <span>صفحه {page.toLocaleString("fa-IR")}</span>
    {hasMore&&page<10000&&<Link href={`${base}?page=${page+1}`}>صفحه بعد <LeftArrow/></Link>}
  </nav>;
}
export function PortalMetric({title,value,icon,primary=false}:{title:string;value:number;icon:SidebarIconName;primary?:boolean}){
  return <article className={`brokerage-live-card brokerage-live-metric${primary?" brokerage-live-metric--primary":""}`}><div className="brokerage-live-metric__top"><span>{title}</span><span className="brokerage-live-icon"><SidebarIcon name={icon}/></span></div><strong>{value.toLocaleString("fa-IR")}</strong><small>ثبت‌شده برای همین کارگزاری</small></article>;
}
export function PortalQuickLink({href,title,description,icon}:{href:string;title:string;description:string;icon:SidebarIconName}){
  return <Link href={href} className="brokerage-live-quick"><span className="brokerage-live-icon"><SidebarIcon name={icon}/></span><div><strong>{title}</strong><small>{description}</small></div><LeftArrow/></Link>;
}
export function PortalEmpty({title,description,icon="cases"}:{title:string;description?:string;icon?:SidebarIconName}){
  return <div className="brokerage-live-empty" role="status"><span className="brokerage-live-icon"><SidebarIcon name={icon}/></span><strong>{title}</strong>{description&&<p>{description}</p>}</div>;
}
export function BrokerageOperationsTable({label="سوابق عملیات مالی هنوز در دسترس نیست."}:{label?:string}) {
  return <div className="brokerage-table-wrap"><div className="brokerage-action-table" role="table" aria-label="عملیات قابل پیگیری"><div className="brokerage-action-table__row brokerage-action-table__head" role="row">
    {["اقدام","وضعیت","سررسید","مبلغ","نوع عملیات","پرونده / دوره"].map(title=><span key={title} role="columnheader">{title}</span>)}
  </div><PortalEmpty title={label} description="پس از فراهم شدن دسترسی، سوابق این بخش نمایش داده می‌شود."/></div></div>;
}
