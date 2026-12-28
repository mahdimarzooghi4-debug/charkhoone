import Link from "next/link";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon as AdminStyleIcon } from "@/components/organization/OrganizationSidebar";

import type { OwnBrokerage } from "@/lib/brokeragePortalData";
import { brokerageIdentityText } from "@/lib/brokerageDisplay";
import { brokerageOperatorName } from "./portalApi";

export type SidebarIconName="home"|"personnel"|"plans"|"cases"|"payments"|"settings"|"revenue"|"logout"|"manager"|"check";
const iconPaths:Record<SidebarIconName,string>={home:"M3 11l9-8 9 8M5 10v10h14V10M9 20v-6h6v6",personnel:"M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75",plans:"M4 3h12l4 4v14H4zM16 3v5h4M8 12h8M8 16h6",cases:"M3 20V7h7l2 3h9v10zM3 11h18",payments:"M3 8h17m-4-4 4 4-4 4M21 16H4m4-4-4 4 4 4",settings:"M4 7h16M4 17h16M8 4v6M16 14v6",revenue:"M4 20V4m0 16h16M8 15v-3m5 3V9m5 6V5",logout:"M10 5H5v14h5M9 12h12m-4-4 4 4-4 4",manager:"M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8M4 21v-2a5 5 0 0 1 5-5h6a5 5 0 0 1 5 5v2",check:"M4 12l5 5L20 6"};
export function SidebarIcon({name}:{name:SidebarIconName}){if(name==="settings")return <AdminStyleIcon name="settings"/>;return <svg aria-hidden="true" width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round"><path d={iconPaths[name]}/></svg>}
type Section="own"|"home"|"cases"|"agreements"|"receive-transfer"|"settings";
export function LeftArrow(){return <svg aria-hidden="true" className="brokerage-left-arrow" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M15 5l-7 7 7 7"/></svg>;}
export async function BrokeragePortalFrame({children,partner,active="own",employeeRole,employeeAgreementReadAvailable=false,employeeProfitAvailable=false}:{children:React.ReactNode;partner?:OwnBrokerage;agreements?:boolean;active?:Section;employeeRole?:"viewer"|"operations";employeeAgreementReadAvailable?:boolean;employeeProfitAvailable?:boolean}) {
  const base=partner?`/partner/brokerage/${partner.brokerageId}`:null;
  // A partner is supplied only after the scoped API has authorized the exact manager.
  const managerName=partner?await brokerageOperatorName():null;
  const items:{label:string;href:string;icon:SidebarIconName;section:Section}[]=base&&employeeRole?[{label:"خانه",href:base,icon:"home",section:"home"},...(employeeAgreementReadAvailable||employeeProfitAvailable?[{label:employeeProfitAvailable?"منابع و سود":"توافق‌ها",href:base+"/agreements",icon:"revenue" as const,section:"agreements" as const}]:[])]:base?[
    {label:"خانه",href:base,icon:"home",section:"home"},
    {label:"پرونده‌ها",href:base+"/cases",icon:"cases",section:"cases"},
    {label:"منابع و سود",href:base+"/agreements",icon:"revenue",section:"agreements"},
    {label:"دریافت و پرداخت",href:base+"/receive-transfer",icon:"payments",section:"receive-transfer"},
    {label:"تنظیمات",href:base+"/settings",icon:"settings",section:"settings"},
  ]:[{label:"کارگزاری‌های من",href:"/partner/brokerage",icon:"home",section:"own"}];
  return <div className="brokerage-shell brokerage-live">
    <main className="brokerage-shell__main"><section className="brokerage-dashboard">{children}</section></main>
    <aside className="brokerage-sidebar" aria-label="ناوبری پنل کارگزاری">
      <div className="brokerage-sidebar__brand"><BrandLogo source="hub" className="brokerage-sidebar__logo"/>
        <div className="brokerage-sidebar__identity"><strong>{partner?brokerageIdentityText(partner.name,"کارگزاری"):"کارگزاری چارخونه"}</strong>{managerName&&<span className="brokerage-manager-name">{managerName}</span>}<span>{partner?(employeeRole?"کارمند کارگزاری":"مدیر کارگزاری"):"پنل کارگزاری"}</span></div>
      </div>
      <nav className="brokerage-sidebar__nav">{items.map(item=><Link key={item.label} href={item.href} className={`brokerage-sidebar__link${item.section===active?" brokerage-sidebar__link--active":""}`} aria-current={item.section===active?"page":undefined}><span>{item.label}</span><SidebarIcon name={item.icon}/></Link>)}</nav>
      {process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true"&&<a href="/brokerage-auth/sign_out?rd=/" className="brokerage-sidebar__link brokerage-sidebar__logout"><span>خروج از حساب</span></a>}
    </aside>
  </div>;
}
export function PortalHeading({title,description}:{title:string;description:string;identity?:string}) {
  return <header className="brokerage-dashboard__header"><div className="brokerage-dashboard__copy"><p className="brokerage-live-eyebrow">پنل کارگزاری / {title}</p><h1>{title}</h1><p>{description}</p></div></header>;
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
  return <div className="brokerage-table-wrap"><div className="brokerage-action-table" role="table" aria-label="فعالیت‌های اخیر"><div className="brokerage-action-table__row brokerage-action-table__head" role="row">
    {["اقدام","وضعیت","سررسید","مبلغ","نوع عملیات","پرونده / دوره"].map(title=><span key={title} role="columnheader">{title}</span>)}
  </div><PortalEmpty title={label} description="پس از فراهم شدن دسترسی، سوابق این بخش نمایش داده می‌شود."/></div></div>;
}
