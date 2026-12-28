import {PlatformRevenueShare} from "@/components/brokerage/PlatformRevenueShare";
import {parsePlatformRevenue,platformRevenueWebEnabled} from "@/lib/brokeragePlatformRevenue";
import Link from "next/link";
import { notFound } from "next/navigation";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode,pilotApiRequest } from "@/lib/pilotOperations";
import { brokerageId,brokeragePageNumber,parseBrokerageAgreementPage } from "@/lib/brokeragePortalData";
import { parseResourcesPage,parseMonthlyProfitPage } from "@/lib/brokerageProfitData";
import { brokerageIdentityText } from "@/lib/brokerageDisplay";
import { ResourceOverview,MonthlyProfitOverview } from "@/components/brokerage/ResourceAndProfit";

export const dynamic="force-dynamic";
type Query={partner?:string|string[];resourcesPage?:string|string[];profitsPage?:string|string[];shareResult?:string|string[]};
export default async function AdminBrokerageResources({searchParams}:{searchParams:Promise<Query>}){
  if((await readAdminPanelAccess()).mode!=="admin"||isAdminPreviewMode())return <p role="alert">دسترسی تأیید نشد.</p>;
  const query=await searchParams,id=query.partner;
  const rpage=brokeragePageNumber(query.resourcesPage),ppage=brokeragePageNumber(query.profitsPage);
  if(!brokerageId(id)||rpage===null||ppage===null)notFound();
  const root="/api/v1/admin/brokerages/"+id.toLowerCase();
  const [resources,profits,agreementPage]=await Promise.all([
    pilotApiRequest<unknown>(root+"/resources?page="+rpage).then(x=>parseResourcesPage(x,id,rpage)).catch(()=>null),
    pilotApiRequest<unknown>(root+"/monthly-profits?page="+ppage).then(x=>parseMonthlyProfitPage(x,id,ppage)).catch(()=>null),
    pilotApiRequest<unknown>("/api/v1/pilot/settings/revenue-agreements/brokerages/"+id.toLowerCase()+"?page=1").then(x=>{
      if(!x||typeof x!=="object"||Array.isArray(x))return null;
      const r=x as Record<string,unknown>;
      if(r.kind!=="brokerages"||r.partnerId!==id.toLowerCase()||!Array.isArray(r.items))return null;
      return parseBrokerageAgreementPage({brokerageId:r.partnerId,name:r.partnerName,page:r.page,hasMore:r.hasMore,items:r.items.map(item=>{
        if(!item||typeof item!=="object"||Array.isArray(item))return null;
        const a=item as Record<string,unknown>;
        return {agreementId:a.id,contractReference:a.contractReference,ratePercent:a.ratePercent,startsOn:a.startsOn,endsOn:a.endsOn};
      })},id,1);
    }).catch(()=>null),
  ]);
  const href=(r:number,p:number)=>"/admin/partners/brokerage-resources?"+new URLSearchParams({partner:id,resourcesPage:String(r),profitsPage:String(p)});
  const platformShare=platformRevenueWebEnabled()?await pilotApiRequest<unknown>(root+"/platform-revenue").then(x=>parsePlatformRevenue(x,id)).catch(()=>null):null;
  const name=resources?.name??profits?.name??agreementPage?.name;
  const agreementHref="/admin/partners/revenue-agreements?kind=brokerages&partner="+id;
  const date=(v:string)=>new Date(v+"T00:00:00Z").toLocaleDateString("fa-IR-u-ca-persian",{timeZone:"UTC"});
  return <section className="admin-users admin-users--staff-management admin-brokerage-resources" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>منابع و سود کارگزاری</h1><p>{name?brokerageIdentityText(name,"کارگزاری"):"اطلاعات مجموعه در دسترس نیست."}</p></div><Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/partners/brokerage-people?partner="+id}>بازگشت به مدیریت کارگزاری <span dir="ltr" aria-hidden="true">‹</span></Link></header>
    <section className="admin-users__create admin-brokerage-contract-share">
      <div className="admin-partner-card-heading"><h2>سهم قراردادی چارخونه</h2><Link className="admin-flow-button admin-flow-button--secondary" href={agreementHref}>قراردادهای مالی کارگزاری <span dir="ltr" aria-hidden="true">‹</span></Link></div>
      <p>درصد سهم از درآمد مشمول هر قرارداد؛ جدا از سود واقعی منابع.</p>
      {!agreementPage?<p role="status">اطلاعات قراردادها در دسترس نیست.</p>:agreementPage.items.length===0?<p role="status">هنوز درصد سهم چارخونه در قراردادی ثبت نشده است.</p>:<>
        <div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>مرجع قرارداد</th><th>درصد سهم چارخونه</th><th>شروع</th><th>پایان</th></tr></thead><tbody>
          {agreementPage.items.map(a=><tr key={a.agreementId}><td>{a.contractReference}</td><td><strong>{Number(a.ratePercent).toLocaleString("fa-IR",{maximumFractionDigits:4})+"٪"}</strong></td><td>{date(a.startsOn)}</td><td>{a.endsOn?date(a.endsOn):"نامحدود"}</td></tr>)}
        </tbody></table></div>{agreementPage.hasMore&&<Link href={agreementHref}>مشاهده همه قراردادها</Link>}
      </>}
      <small>این درصد به‌تنهایی مبلغ درآمد یا مبلغ پرداخت‌شده را مشخص نمی‌کند.</small>
    </section>
    {platformShare&&<PlatformRevenueShare data={platformShare} result={typeof query.shareResult==="string"?query.shareResult:undefined}/>}
    <ResourceOverview data={resources} exportHref={"/admin/partners/brokerage-resources/"+id+"/reports/brokerage-resources"} href={n=>href(n,ppage)}/>
    <MonthlyProfitOverview id={id} data={profits} exportHref={"/admin/partners/brokerage-resources/"+id+"/reports/brokerage-monthly-profits"} href={n=>href(rpage,n)}/>
  </section>;
}
