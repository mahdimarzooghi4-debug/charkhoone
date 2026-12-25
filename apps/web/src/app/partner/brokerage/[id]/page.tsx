import Link from "next/link";
import { notFound } from "next/navigation";
import { brokerageId } from "@/lib/brokeragePortalData";
import { getBrokerageOverview } from "../portalApi";
import { BrokeragePortalFrame,BrokerageOperationsTable } from "../BrokeragePortalFrame";
export const dynamic="force-dynamic";
export default async function BrokerageHomePage({params}:{params:Promise<{id:string}>}) {
  const {id}=await params;if(!brokerageId(id))notFound();
  const data=await getBrokerageOverview(id);if(!data)notFound();
  const base=`/partner/brokerage/${data.brokerageId}`;
  return <BrokeragePortalFrame partner={data} active="home">
    <header className="brokerage-dashboard__header"><div className="brokerage-operator"><div className="brokerage-operator__copy"><strong>مرکز عملیات</strong><span>{data.name}</span></div><span className="brokerage-operator__avatar brokerage-operator__avatar--generic" aria-hidden="true"><img src="/brand/dashboard-nav-user.svg" width={22} height={22} alt=""/></span></div><div className="brokerage-dashboard__copy"><h1>خانه</h1><p>صف پیگیری و دسترسی به سوابق کارگزاری</p></div></header>
    <section className="brokerage-section"><h2>عملیات قابل پیگیری</h2><BrokerageOperationsTable/><Link className="brokerage-view-all" href={base+"/receive-transfer"}>مشاهده همه عملیات ‹</Link></section>
    <nav className="brokerage-section" aria-label="دسترسی سریع کارگزاری"><Link className="brokerage-view-all" href={base+"/agreements"}>منابع و سود ‹</Link><Link className="brokerage-view-all" href={base+"/settings"}>خطاهای تطبیق ‹</Link></nav>
  </BrokeragePortalFrame>;
}
