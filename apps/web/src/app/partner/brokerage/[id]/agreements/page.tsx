import { notFound } from "next/navigation";
import { brokerageDisplayText } from "@/lib/brokerageDisplay";
import { brokerageId,brokeragePageNumber } from "@/lib/brokeragePortalData";
import { getBrokerageAgreements,getBrokerageOverview,getBrokerageEmployeeOverview,getBrokerageEmployeeAgreements } from "../../portalApi";
import { BrokeragePortalFrame,PortalHeading,PortalPager,PortalEmpty } from "../../BrokeragePortalFrame";

export const dynamic="force-dynamic";
const date=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"UTC"}).format(new Date(value+"T00:00:00Z"));
const rate=(value:string)=>value.replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)]).replace(".","٫")+"٪";
export default async function BrokerageAgreementsPage({params,searchParams}:{params:Promise<{id:string}>;searchParams:Promise<{page?:string|string[]}>}) {
  const {id}=await params; const page=brokeragePageNumber((await searchParams).page);
  if(!brokerageId(id)||page===null)notFound();
  const overview=await getBrokerageOverview(id);
  const employee=overview?null:await getBrokerageEmployeeOverview(id);
  if(!overview&&!employee)notFound();
  if(employee&&employee.agreementReadAvailable!==true)notFound();
  const data=employee?await getBrokerageEmployeeAgreements(id,page):overview?.agreementReadAvailable?await getBrokerageAgreements(id,page):null;
  if(employee&&!data)notFound();
  if(!data)return <BrokeragePortalFrame partner={overview!} active="agreements"><PortalHeading title="منابع و سود" description="توافق‌های ثبت‌شده همین کارگزاری" identity={(overview??employee)!.name}/><section className="brokerage-live-surface"><PortalEmpty title="اطلاعات منابع و سود هنوز در دسترس نیست." icon="plans"/></section></BrokeragePortalFrame>;
  return <BrokeragePortalFrame partner={data} agreements active="agreements" employeeRole={employee?.role} employeeAgreementReadAvailable={!!employee}>
    <PortalHeading title="منابع و سود" description="توافق‌های ثبت‌شده برای همین کارگزاری" identity={(overview??employee)!.name}/>
    <p className="brokerage-live-note" role="note">درصدها نشان‌دهنده سهم توافق‌شده‌اند، نه سود قطعی یا مبالغ پرداخت‌شده.</p>
    <section className="brokerage-live-surface brokerage-section"><h2>توافق‌های ثبت‌شده</h2>{overview&&<a href={`/partner/brokerage/${data.brokerageId}/reports/brokerage-agreements`} className="brokerage-live-action">خروجی اکسل</a>}
      {data.items.length===0?<PortalEmpty title="در این صفحه توافقی ثبت نشده است." icon="plans"/>:
        <div className="brokerage-table-wrap"><table className="brokerage-live-table" aria-label="توافق‌های ثبت‌شده سهم درآمد چارخونه"><thead><tr><th scope="col">مرجع توافق</th><th scope="col">درصد سهم</th><th scope="col">تاریخ شروع</th><th scope="col">تاریخ پایان</th></tr></thead>
          <tbody>{data.items.map(item=><tr key={item.agreementId}><th scope="row"><bdi>{brokerageDisplayText(item.contractReference,"مرجع ثبت‌شده")}</bdi></th><td>{rate(item.ratePercent)}</td><td>{date(item.startsOn)}</td><td>{item.endsOn?date(item.endsOn):"بدون تاریخ پایان"}</td></tr>)}</tbody></table></div>}
      <PortalPager base={`/partner/brokerage/${data.brokerageId}/agreements`} page={page} hasMore={data.hasMore}/>
    </section>
  </BrokeragePortalFrame>;
}
