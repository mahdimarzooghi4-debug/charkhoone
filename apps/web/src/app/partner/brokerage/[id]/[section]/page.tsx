import Link from "next/link";
import { notFound } from "next/navigation";
import { brokerageId } from "@/lib/brokeragePortalData";
import { getBrokerageOverview } from "../../portalApi";
import { BrokeragePortalFrame,PortalHeading,BrokerageOperationsTable } from "../../BrokeragePortalFrame";
export const dynamic="force-dynamic";
export default async function BrokerageSection({params}:{params:Promise<{id:string;section:string}>}){
 const {id,section}=await params;if(!brokerageId(id)||!(section==="cases"||section==="receive-transfer"||section==="settings"))notFound();
 const data=await getBrokerageOverview(id);if(!data)notFound();
 const base=`/partner/brokerage/${data.brokerageId}`;
 return <BrokeragePortalFrame partner={data} active={section}>
  {section==="cases"?<><PortalHeading title="پرونده‌ها" description="پرونده‌های همین کارگزاری"/><BrokerageOperationsTable label="دسترسی به پرونده‌های مالی این کارگزاری هنوز برقرار نشده است."/></>:section==="receive-transfer"?<><PortalHeading title="دریافت و انتقال" description="سوابق مالی کارگزاری"/><BrokerageOperationsTable label="سوابق دریافت و انتقال هنوز در دسترس نیست."/></>:<><PortalHeading title="تنظیمات" description="کاربران و دسترسی‌های همین کارگزاری"/><section className="brokerage-section"><h2>کاربران</h2><article className="brokerage-live-card"><p>کاربران فعال: {data.activeStaffCount.toLocaleString("fa-IR")}</p>{process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED==="true"&&<Link href={base+"/staff"} className="brokerage-live-action">مدیریت کاربران</Link>}</article><h2>خطاهای تطبیق</h2><p className="brokerage-live-card" role="status">سوابق تطبیق مالی هنوز در دسترس نیست.</p></section></>}
 </BrokeragePortalFrame>;
}
