import {PlatformRevenueShare} from "@/components/brokerage/PlatformRevenueShare";
import {readPlatformRevenue} from "../../platformRevenueApi";
import { notFound } from "next/navigation";
import { brokerageDisplayText } from "@/lib/brokerageDisplay";
import { brokerageId,brokeragePageNumber } from "@/lib/brokeragePortalData";
import { hasEmployeeProfitAccess } from "@/lib/brokerageProfitData";
import { getBrokerageAgreements,getBrokerageOverview,getBrokerageEmployeeOverview,getBrokerageEmployeeAgreements } from "../../portalApi";
import { brokerageProfitWebEnabled,readResources,readMonthlyProfit,readEmployeeProfitCapabilities } from "../../profitApi";
import { ResourceOverview,MonthlyProfitOverview } from "@/components/brokerage/ResourceAndProfit";
import { BrokeragePortalFrame,PortalHeading,PortalPager,PortalEmpty } from "../../BrokeragePortalFrame";
import Link from "next/link";

export const dynamic="force-dynamic";
const date=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"UTC"}).format(new Date(value+"T00:00:00Z"));
const rate=(value:string)=>value.replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)]).replace(".","٫")+"٪";
type Query={shareResult?:string|string[];page?:string|string[];resourcesPage?:string|string[];profitsPage?:string|string[];result?:string|string[];requestId?:string|string[];reportId?:string|string[]};
export default async function BrokerageAgreementsPage({params,searchParams}:{params:Promise<{id:string}>;searchParams:Promise<Query>}) {
  const {id}=await params; const query=await searchParams;
  const page=brokeragePageNumber(query.page),resourcesPage=brokeragePageNumber(query.resourcesPage),profitsPage=brokeragePageNumber(query.profitsPage);
  if(!brokerageId(id)||page===null||resourcesPage===null||profitsPage===null)notFound();
  const overview=await getBrokerageOverview(id);
  const employee=overview?null:await getBrokerageEmployeeOverview(id);
  if(!overview&&!employee)notFound();
  const capabilities=employee?await readEmployeeProfitCapabilities(id):null;
  const profitAccess=hasEmployeeProfitAccess(capabilities);
  const agreementAccess=!!employee&&employee.agreementReadAvailable===true&&process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_AGREEMENTS_WEB_ENABLED==="true";
  if(employee&&!agreementAccess&&!profitAccess)notFound();
  // Agreement and finance permissions are independent. In particular a staff
  // member may report/request profit without seeing individual resource rows.
  const readResource=!!overview||capabilities?.resourcesRead===true;
  const readProfit=!!overview||profitAccess;
  const [data,resources,profits]=await Promise.all([
    agreementAccess?getBrokerageEmployeeAgreements(id,page):overview?.agreementReadAvailable?getBrokerageAgreements(id,page):null,
    readResource?readResources(id,resourcesPage):null,
    readProfit?readMonthlyProfit(id,profitsPage):null,
  ]);
  if(employee&&!profitAccess&&!data)notFound();
  const platformShare=overview?await readPlatformRevenue(id):null;
  const partner=overview??employee!;
  const base="/partner/brokerage/"+id.toLowerCase()+"/agreements";
  const href=(r:number,p:number,a:number)=>base+"?"+new URLSearchParams({resourcesPage:String(r),profitsPage:String(p),page:String(a)});
  const canSubmitReport=brokerageProfitWebEnabled()&&(!!overview||capabilities?.profitsReport===true);
  const canRequestPayment=brokerageProfitWebEnabled()&&(!!overview||capabilities?.profitsRequest===true);
  // A report-only employee must not be forced to read the resource ledger.
  // The backend verifies the period, evidence and amount independently.
  const canReport=readResource?!!resources?.hasConfirmedResources&&(BigInt(resources.bankInRial)+BigInt(resources.settlementInRial)>0n):capabilities?.profitsReport===true;
  return <BrokeragePortalFrame partner={partner} agreements={!!data} active="agreements" employeeRole={employee?.role} employeeAgreementReadAvailable={agreementAccess} employeeProfitAvailable={profitAccess}>
    <PortalHeading title={employee&&!profitAccess?"توافق‌ها":"منابع و سود"} description={employee&&!profitAccess?"توافق‌های ثبت‌شده همین کارگزاری":"گردش تأییدشده منابع و عملکرد واقعی ماهانه"} identity={partner.name}/>
    {overview&&(platformShare?<PlatformRevenueShare data={platformShare} manager result={typeof query.shareResult==="string"?query.shareResult:undefined}/>:<section className="brokerage-live-surface brokerage-section"><h2>سهم قراردادی چارخونه</h2><p role="status">{overview.agreementReadAvailable?"اطلاعات سهم در حال حاضر در دسترس نیست؛ دوباره تلاش کنید.":"دسترسی توافق‌های مالی برای این حساب فعال نیست. برای فعال‌سازی به مدیر چارخونه مراجعه کنید."}</p></section>)}
    {readResource&&<ResourceOverview data={resources} exportHref={overview?"/partner/brokerage/"+id+"/reports/brokerage-resources":undefined} href={n=>href(n,profitsPage,page)}/>}
    {readProfit&&<MonthlyProfitOverview id={id} data={profits} exportHref={overview?"/partner/brokerage/"+id+"/reports/brokerage-monthly-profits":undefined} canSubmitReport={canSubmitReport} canRequestPayment={canRequestPayment} canReport={canReport} query={query} href={n=>href(resourcesPage,n,page)}/>}

    {data?<section className="brokerage-live-surface brokerage-section"><div className="brokerage-live-heading"><h2>توافق‌های ثبت‌شده</h2>{overview&&<a href={`/partner/brokerage/${data.brokerageId}/reports/brokerage-agreements`} className="brokerage-live-action brokerage-compact-export">خروجی اکسل</a>}</div>
      <p className="brokerage-live-note" role="note">درصدها نشان‌دهنده سهم توافق‌شده‌اند، نه سود قطعی یا مبالغ پرداخت‌شده.</p>
      {data.items.length===0?<PortalEmpty title="در این صفحه توافقی ثبت نشده است." icon="plans"/>:
        <div className="brokerage-table-wrap"><table className="brokerage-live-table" aria-label="توافق‌های ثبت‌شده سهم درآمد چارخونه"><thead><tr><th scope="col">مرجع توافق</th><th scope="col">درصد سهم</th><th scope="col">تاریخ شروع</th><th scope="col">تاریخ پایان</th></tr></thead>
          <tbody>{data.items.map(item=><tr key={item.agreementId}><th scope="row"><bdi>{brokerageDisplayText(item.contractReference,"مرجع ثبت‌شده")}</bdi></th><td>{rate(item.ratePercent)}</td><td>{date(item.startsOn)}</td><td>{item.endsOn?date(item.endsOn):"بدون تاریخ پایان"}</td></tr>)}</tbody></table></div>}
      {employee&&!profitAccess?<PortalPager base={base} page={page} hasMore={data.hasMore}/>:<nav aria-label="صفحات توافق‌ها" className="brokerage-live-pager">{page>1&&<Link href={href(resourcesPage,profitsPage,page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>{data.hasMore&&page<10000&&<Link href={href(resourcesPage,profitsPage,page+1)}>صفحه بعد ‹</Link>}</nav>}
    </section>:overview||agreementAccess?<section className="brokerage-live-surface"><PortalEmpty title="توافق‌های ثبت‌شده در دسترس نیست." icon="plans"/></section>:null}
  </BrokeragePortalFrame>;
}
