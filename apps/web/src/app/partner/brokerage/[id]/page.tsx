import Link from "next/link";
import { notFound } from "next/navigation";
import { brokerageId } from "@/lib/brokeragePortalData";
import { getBrokerageOverview,getBrokerageEmployeeOverview } from "../portalApi";
import { staffRequest } from "./staff/staffApi";
import { readEmployeeProfitCapabilities } from "../profitApi";
import { hasEmployeeProfitAccess } from "@/lib/brokerageProfitData";
import { BrokeragePortalFrame,BrokerageOperationsTable,PortalHeading,PortalMetric,PortalQuickLink,LeftArrow,SidebarIcon } from "../BrokeragePortalFrame";
export const dynamic="force-dynamic";
export default async function BrokerageHomePage({params}:{params:Promise<{id:string}>}) {
  const {id}=await params;if(!brokerageId(id))notFound();
  const data=await getBrokerageOverview(id);
  if(!data){
    const employee=await getBrokerageEmployeeOverview(id);if(!employee)notFound();
    const agreementAccess=employee.agreementReadAvailable===true&&process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_AGREEMENTS_WEB_ENABLED==="true";
    const profitAccess=hasEmployeeProfitAccess(await readEmployeeProfitCapabilities(id));
    return <BrokeragePortalFrame partner={employee} employeeRole={employee.role} employeeAgreementReadAvailable={agreementAccess} employeeProfitAvailable={profitAccess} active="home">
      <PortalHeading title="خانه" description="میزکار کارکنان همین کارگزاری"/>
      <section className="brokerage-workspace"><div><p className="brokerage-workspace__label">میز کار</p><h2>عضویت فعال کارگزاری</h2><p>نقش ثبت‌شده: {employee.role==="viewer"?"فقط مشاهده":"عملیات"}</p><p>{agreementAccess?"اختیار مشاهده توافق‌های همین کارگزاری فعال است.":"اختیار مشاهده توافق‌ها هنوز برای این حساب تعریف نشده است."}</p><p>دسترسی مالی یا مدیریت کاربران مستقل است.</p>{(agreementAccess||profitAccess)&&<Link className="brokerage-live-action" href={"/partner/brokerage/"+employee.brokerageId+"/agreements"}>{profitAccess?"منابع و سود":"مشاهده توافق‌ها"} <LeftArrow/></Link>}</div><div className="brokerage-workspace__status"><span className="brokerage-workspace__badge"><SidebarIcon name="check"/>عضویت فعال</span></div></section>
    </BrokeragePortalFrame>;
  }
  const base=`/partner/brokerage/${data.brokerageId}`;
  const staffAccess=await staffRequest(id);
  return <BrokeragePortalFrame partner={data} active="home">
    <PortalHeading title="خانه" description="خلاصه وضعیت و پیگیری عملیات کارگزاری" identity={data.name}/>
    <section className="brokerage-workspace"><div><p className="brokerage-workspace__label">میز کار</p><h2>مدیریت دسترسی‌ها و توافق‌های کارگزاری</h2><p>دسترسی‌ها و توافق‌های کارگزاری را مدیریت کنید.</p><div className="brokerage-workspace__actions">{staffAccess!==null&&<Link className="brokerage-live-action" href={base+"/staff"}><SidebarIcon name="personnel"/> مدیریت کاربران <LeftArrow/></Link>}<Link className="brokerage-workspace__secondary" href={base+"/agreements"}><SidebarIcon name="plans"/> توافق‌ها <LeftArrow/></Link></div></div><div className="brokerage-workspace__status"><span className="brokerage-workspace__badge"><SidebarIcon name="check"/> کارگزاری فعال</span><strong>دسترسی مدیریت</strong><small>ثبت‌شده برای همین مجموعه</small></div></section>
    <section className="brokerage-live-grid" aria-label="خلاصه کاربران کارگزاری">
      <PortalMetric title="کاربران ثبت‌شده" value={data.staffCount} icon="personnel" primary/>
      <PortalMetric title="کاربران فعال" value={data.activeStaffCount} icon="check"/>
      <PortalMetric title="مدیران فعال" value={data.activeManagerCount} icon="manager"/>
    </section>
    <section className="brokerage-live-surface brokerage-section"><div className="brokerage-live-heading"><h2>فعالیت‌های اخیر</h2><Link className="brokerage-view-all" href={base+"/receive-transfer"}>مشاهده همه فعالیت‌ها <LeftArrow/></Link></div><BrokerageOperationsTable/></section>
    <nav className="brokerage-section" aria-label="دسترسی سریع کارگزاری"><h2>دسترسی سریع</h2><div className="brokerage-live-grid">
      <PortalQuickLink href={base+"/cases"} title="پرونده‌ها" description="مشاهده وضعیت پرونده‌ها" icon="cases"/>
      <PortalQuickLink href={base+"/agreements"} title="منابع و سود" description="توافق‌های همین کارگزاری" icon="revenue"/>
      <PortalQuickLink href={base+"/settings"} title="تنظیمات" description="کاربران و دسترسی‌ها" icon="settings"/>
    </div></nav>
  </BrokeragePortalFrame>;
}
