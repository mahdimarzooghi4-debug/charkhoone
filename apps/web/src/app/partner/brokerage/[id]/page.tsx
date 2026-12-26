import Link from "next/link";
import { notFound } from "next/navigation";
import { brokerageId } from "@/lib/brokeragePortalData";
import { getBrokerageOverview } from "../portalApi";
import { BrokeragePortalFrame,BrokerageOperationsTable,PortalHeading,PortalMetric,PortalQuickLink,LeftArrow } from "../BrokeragePortalFrame";
export const dynamic="force-dynamic";
export default async function BrokerageHomePage({params}:{params:Promise<{id:string}>}) {
  const {id}=await params;if(!brokerageId(id))notFound();
  const data=await getBrokerageOverview(id);if(!data)notFound();
  const base=`/partner/brokerage/${data.brokerageId}`;
  return <BrokeragePortalFrame partner={data} active="home">
    <PortalHeading title="خانه" description="خلاصه وضعیت و پیگیری عملیات کارگزاری" identity={data.name}/>
    <section className="brokerage-live-grid" aria-label="خلاصه کاربران کارگزاری">
      <PortalMetric title="کاربران ثبت‌شده" value={data.staffCount} icon="personnel" primary/>
      <PortalMetric title="کاربران فعال" value={data.activeStaffCount} icon="home"/>
      <PortalMetric title="مدیران فعال" value={data.activeManagerCount} icon="settings"/>
    </section>
    <section className="brokerage-live-surface brokerage-section"><div className="brokerage-live-heading"><h2>عملیات قابل پیگیری</h2><Link className="brokerage-view-all" href={base+"/receive-transfer"}>مشاهده همه عملیات <LeftArrow/></Link></div><BrokerageOperationsTable/></section>
    <nav className="brokerage-section" aria-label="دسترسی سریع کارگزاری"><h2>دسترسی سریع</h2><div className="brokerage-live-grid">
      <PortalQuickLink href={base+"/cases"} title="پرونده‌ها" description="مشاهده وضعیت پرونده‌ها" icon="personnel"/>
      <PortalQuickLink href={base+"/agreements"} title="منابع و سود" description="توافق‌های همین کارگزاری" icon="plans"/>
      <PortalQuickLink href={base+"/settings"} title="تنظیمات" description="کاربران و دسترسی‌ها" icon="settings"/>
    </div></nav>
  </BrokeragePortalFrame>;
}
