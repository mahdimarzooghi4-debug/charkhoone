import Link from "next/link";
import { notFound } from "next/navigation";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest } from "@/lib/pilotOperations";
import { brokerageId,brokeragePageNumber } from "@/lib/brokeragePortalData";
import { parseResourcesPage,parseMonthlyProfitPage } from "@/lib/brokerageProfitData";
import { brokerageIdentityText } from "@/lib/brokerageDisplay";
import { ResourceOverview,MonthlyProfitOverview } from "@/components/brokerage/ResourceAndProfit";

export const dynamic="force-dynamic";
type Query={partner?:string|string[];resourcesPage?:string|string[];profitsPage?:string|string[]};
export default async function AdminBrokerageResources({searchParams}:{searchParams:Promise<Query>}){
  if((await readAdminPanelAccess()).mode!=="admin"||isAdminPreviewMode())return <p role="alert">دسترسی تأیید نشد.</p>;
  const query=await searchParams,id=query.partner;
  const rpage=brokeragePageNumber(query.resourcesPage),ppage=brokeragePageNumber(query.profitsPage);
  if(!brokerageId(id)||rpage===null||ppage===null)notFound();
  const root="/api/v1/admin/brokerages/"+id.toLowerCase();
  const [resources,profits]=await Promise.all([
    pilotApiRequest<unknown>(root+"/resources?page="+rpage).then(x=>parseResourcesPage(x,id,rpage)).catch(()=>null),
    pilotApiRequest<unknown>(root+"/monthly-profits?page="+ppage).then(x=>parseMonthlyProfitPage(x,id,ppage)).catch(()=>null),
  ]);
  const href=(r:number,p:number)=>"/admin/partners/brokerage-resources?"+new URLSearchParams({partner:id,resourcesPage:String(r),profitsPage:String(p)});
  const name=resources?.name??profits?.name;
  return <section className="admin-users admin-users--staff-management" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>منابع و سود کارگزاری</h1><p>{name?brokerageIdentityText(name,"کارگزاری"):"اطلاعات مجموعه در دسترس نیست."}</p></div><Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/partners/brokerage-people?partner="+id}>بازگشت به مدیریت کارگزاری ‹</Link></header>
    <ResourceOverview data={resources} exportHref={"/admin/partners/brokerage-resources/"+id+"/reports/brokerage-resources"} href={n=>href(n,ppage)}/>
    <MonthlyProfitOverview id={id} data={profits} exportHref={"/admin/partners/brokerage-resources/"+id+"/reports/brokerage-monthly-profits"} href={n=>href(rpage,n)}/>
  </section>;
}
