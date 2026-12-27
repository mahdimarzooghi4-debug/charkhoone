import Link from "next/link";
import { notFound } from "next/navigation";
import { brokerageId } from "@/lib/brokeragePortalData";
import { getBrokerageOverview } from "../../portalApi";
import { BrokerageDocumentaryPanel } from "../BrokerageDocumentaryPanel";
import { staffRequest } from "../staff/staffApi";
import { BrokeragePortalFrame,PortalHeading,BrokerageOperationsTable,PortalMetric,PortalEmpty,LeftArrow } from "../../BrokeragePortalFrame";
export const dynamic="force-dynamic";
export default async function BrokerageSection({params,searchParams}:{params:Promise<{id:string;section:string}>;searchParams:Promise<{page?:string;requestId?:string;result?:string;recordedId?:string}>}){
 const {id,section}=await params;if(!brokerageId(id)||!(section==="cases"||section==="receive-transfer"||section==="settings"))notFound();
 const data=await getBrokerageOverview(id);if(!data)notFound();
 const base=`/partner/brokerage/${data.brokerageId}`;
 const staffAccess=section==="settings"?await staffRequest(id):null;
 return <BrokeragePortalFrame partner={data} active={section}>
  {section==="cases"?<><PortalHeading title="پرونده‌ها" description="پرونده‌های همین کارگزاری" identity={data.name}/><section className="brokerage-live-surface brokerage-section"><h2>فهرست پرونده‌ها</h2><BrokerageOperationsTable label="پرونده‌های مالی فعلاً قابل مشاهده نیستند."/></section></>:section==="receive-transfer"?<><PortalHeading title="دریافت و پرداخت" description="ثبت مستندات مالی کارگزاری" identity={data.name}/><BrokerageDocumentaryPanel id={id} query={await searchParams}/></>:<><PortalHeading title="تنظیمات" description="کاربران و دسترسی‌های همین کارگزاری" identity={data.name}/><section className="brokerage-live-grid" aria-label="خلاصه کاربران کارگزاری">
  <PortalMetric title="کاربران ثبت‌شده" value={data.staffCount} icon="personnel" primary/><PortalMetric title="کاربران فعال" value={data.activeStaffCount} icon="home"/><PortalMetric title="مدیران فعال" value={data.activeManagerCount} icon="settings"/>
  </section><div className="brokerage-settings-grid"><section className="brokerage-live-surface brokerage-section"><h2>مدیریت کاربران</h2><p>مشاهده و مدیریت کاربران معرفی‌شده برای همین کارگزاری.</p>{staffAccess!==null?<Link href={base+"/staff"} className="brokerage-live-action">مدیریت کاربران <LeftArrow/></Link>:<p className="brokerage-live-unavailable" role="status">مدیریت کاربران فعلاً در دسترس نیست.</p>}</section><section className="brokerage-live-surface brokerage-section"><h2>تطبیق مالی</h2><PortalEmpty title="سوابق تطبیق مالی هنوز در دسترس نیست."/></section></div></>}
 </BrokeragePortalFrame>;
}
