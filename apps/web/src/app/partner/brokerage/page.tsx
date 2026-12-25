import { PartnerAccessPending } from "../PartnerAccessPending";
import Link from "next/link";
import { notFound } from "next/navigation";
import { brokeragePageNumber } from "@/lib/brokeragePortalData";
import { listOwnBrokerages } from "./portalApi";
import { BrokeragePortalFrame,PortalHeading,PortalPager } from "./BrokeragePortalFrame";

export const dynamic="force-dynamic";
export default async function MyBrokeragesPage({searchParams}:{searchParams:Promise<{page?:string|string[]}>}) {
  if(process.env.NODE_ENV!=="development"&&(process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED!=="true"||process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED!=="true"))return <PartnerAccessPending kind="brokerage"/>;
  const page=brokeragePageNumber((await searchParams).page);
  if(page===null)notFound();
  const result=await listOwnBrokerages(page);
  if(!result)notFound();
  return <BrokeragePortalFrame>
    <PortalHeading title="کارگزاری‌های من" description="کارگزاری‌هایی که مجوز مدیریت فعال آنها را دارید"/>
    <section className="brokerage-section">
      {result.items.length===0?<p role="status" className="brokerage-live-card">در این صفحه کارگزاری فعالی وجود ندارد.</p>:
        <div className="brokerage-live-grid">{result.items.map(partner=><article key={partner.brokerageId} className="brokerage-live-card">
          <strong>{partner.name}</strong><span className="brokerage-badge brokerage-badge--success">مدیریت فعال</span>
          <Link className="brokerage-live-action" href={`/partner/brokerage/${partner.brokerageId}`}>ورود به پنل</Link>
        </article>)}</div>}
      <PortalPager base="/partner/brokerage" page={page} hasMore={result.hasMore}/>
    </section>
  </BrokeragePortalFrame>;
}
