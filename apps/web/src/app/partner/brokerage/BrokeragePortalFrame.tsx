import Link from "next/link";
import { BrandLogo } from "@/components/marketing/BrandLogo";
import { SidebarIcon, type SidebarIconName } from "@/components/organization/OrganizationSidebar";
import type { OwnBrokerage } from "@/lib/brokeragePortalData";

type Section="own"|"home"|"cases"|"agreements"|"receive-transfer"|"settings";
export function BrokeragePortalFrame({children,partner,active="own"}:{children:React.ReactNode;partner?:OwnBrokerage;agreements?:boolean;active?:Section}) {
  const base=partner?`/partner/brokerage/${partner.brokerageId}`:null;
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
        <div className="brokerage-sidebar__identity"><strong>{partner?.name??"کارگزاری چارخونه"}</strong><span>تیم مدیریت منابع چارخونه</span></div>
      </div>
      <nav className="brokerage-sidebar__nav">{items.map(item=><Link key={item.label} href={item.href} className={`brokerage-sidebar__link${item.section===active?" brokerage-sidebar__link--active":""}`} aria-current={item.section===active?"page":undefined}><span>{item.label}</span><SidebarIcon name={item.icon}/></Link>)}</nav>
      {process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true"&&<a href="/brokerage-auth/sign_out?rd=/" className="brokerage-sidebar__link brokerage-sidebar__logout"><span>خروج از حساب</span><SidebarIcon name="logout"/></a>}
    </aside>
  </div>;
}
export function PortalHeading({title,description}:{title:string;description:string}) {
  return <header className="brokerage-dashboard__header"><div className="brokerage-dashboard__copy"><h1>{title}</h1><p>{description}</p></div></header>;
}
export function PortalPager({base,page,hasMore}:{base:string;page:number;hasMore:boolean}) {
  return <nav aria-label="صفحه‌بندی" className="brokerage-live-pager">
    {page>1&&<Link href={`${base}?page=${page-1}`}>صفحه قبل</Link>}
    <span>صفحه {page.toLocaleString("fa-IR")}</span>
    {hasMore&&page<10000&&<Link href={`${base}?page=${page+1}`}>صفحه بعد</Link>}
  </nav>;
}
export function BrokerageOperationsTable({label="سوابق عملیات مالی هنوز در دسترس نیست."}:{label?:string}) {
  return <div className="brokerage-table-wrap"><div className="brokerage-action-table" role="table" aria-label="عملیات قابل پیگیری"><div className="brokerage-action-table__row brokerage-action-table__head" role="row">
    {["اقدام","وضعیت","سررسید","مبلغ","نوع عملیات","پرونده / دوره"].map(title=><span key={title} role="columnheader">{title}</span>)}
  </div><p role="status" className="brokerage-empty-row">{label}</p></div></div>;
}
