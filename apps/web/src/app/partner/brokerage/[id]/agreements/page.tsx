import { notFound } from "next/navigation";
import { brokerageId,brokeragePageNumber } from "@/lib/brokeragePortalData";
import { getBrokerageAgreements,getBrokerageOverview } from "../../portalApi";
import { BrokeragePortalFrame,PortalHeading,PortalPager } from "../../BrokeragePortalFrame";

export const dynamic="force-dynamic";
const date=(value:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"UTC"}).format(new Date(value+"T00:00:00Z"));
const rate=(value:string)=>value.replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)]).replace(".","٫")+"٪";
export default async function BrokerageAgreementsPage({params,searchParams}:{params:Promise<{id:string}>;searchParams:Promise<{page?:string|string[]}>}) {
  const {id}=await params; const page=brokeragePageNumber((await searchParams).page);
  if(!brokerageId(id)||page===null)notFound();
  const overview=await getBrokerageOverview(id);if(!overview)notFound();
  const data=overview.agreementReadAvailable?await getBrokerageAgreements(id,page):null;
  if(!data)return <BrokeragePortalFrame partner={overview} active="agreements"><PortalHeading title="منابع و سود" description="توافق‌های ثبت‌شده همین کارگزاری"/><p className="brokerage-live-card" role="status">دسترسی به توافق‌ها فعال نیست. اطلاعات منابع و سود هنوز در دسترس نیست.</p></BrokeragePortalFrame>;
  return <BrokeragePortalFrame partner={data} agreements active="agreements">
    <PortalHeading title="منابع و سود" description="توافق‌های ثبت‌شده برای همین کارگزاری؛ فقط مشاهده"/>
    <p className="brokerage-live-card" role="note">درصدهای این فهرست، توافق‌های قراردادی هستند؛ نه بازده صندوق، سود قطعی، مانده یا پرداخت انجام‌شده.</p>
    <section className="brokerage-section"><h2>توافق‌های ثبت‌شده</h2>
      {data.items.length===0?<p className="brokerage-live-card" role="status">در این صفحه توافقی ثبت نشده است.</p>:
        <div className="brokerage-table-wrap"><table className="brokerage-live-table" aria-label="توافق‌های ثبت‌شده سهم درآمد چارخونه"><thead><tr><th scope="col">مرجع توافق</th><th scope="col">درصد سهم</th><th scope="col">تاریخ شروع</th><th scope="col">تاریخ پایان</th></tr></thead>
          <tbody>{data.items.map(item=><tr key={item.agreementId}><th scope="row"><bdi>{item.contractReference}</bdi></th><td>{rate(item.ratePercent)}</td><td>{date(item.startsOn)}</td><td>{item.endsOn?date(item.endsOn):"بدون تاریخ پایان"}</td></tr>)}</tbody></table></div>}
      <PortalPager base={`/partner/brokerage/${data.brokerageId}/agreements`} page={page} hasMore={data.hasMore}/>
    </section>
  </BrokeragePortalFrame>;
}
