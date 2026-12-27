import { PartnerAccessPending } from "../PartnerAccessPending";
import Link from "next/link";
import { notFound, redirect } from "next/navigation";
import { brokerageIdentityText } from "@/lib/brokerageDisplay";
import { brokeragePageNumber } from "@/lib/brokeragePortalData";
import { listOwnBrokerages, readOwnPendingActivation, confirmBrokerageActivation,listOwnBrokerageEmployeeWorkspaces } from "./portalApi";
import { CompleteAuthorizedEntry } from "./CompleteAuthorizedEntry";
import { BrokeragePortalFrame,PortalHeading,PortalPager,PortalEmpty,LeftArrow } from "./BrokeragePortalFrame";

export const dynamic="force-dynamic";
export default async function MyBrokeragesPage({searchParams}:{searchParams:Promise<{page?:string|string[]}>}) {
  if(process.env.NODE_ENV!=="development"&&(process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED!=="true"||process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED!=="true"))return <PartnerAccessPending kind="brokerage"/>;
  const page=brokeragePageNumber((await searchParams).page);
  if(page===null)notFound();
  const result=await listOwnBrokerages(page);
  if(!result){
    const employee=await listOwnBrokerageEmployeeWorkspaces(page);if(!employee)notFound();
    if(page===1&&!employee.hasMore&&employee.items.length===1)redirect("/partner/brokerage/"+encodeURIComponent(employee.items[0].brokerageId));
    return <BrokeragePortalFrame><PortalHeading title="کارگزاری‌های من" description="کارگزاری دارای عضویت فعال"/><section className="brokerage-section">
      {employee.items.length===0?<PortalEmpty title="عضویت فعالی برای شما وجود ندارد." icon="home"/>:<div className="brokerage-live-grid">{employee.items.map(partner=><article key={partner.brokerageId} className="brokerage-live-card"><strong>{brokerageIdentityText(partner.name,"کارگزاری")}</strong><span>کارمند کارگزاری</span><Link className="brokerage-live-action" href={"/partner/brokerage/"+partner.brokerageId}>ورود به پنل <LeftArrow/></Link></article>)}</div>}
      <PortalPager base="/partner/brokerage" page={page} hasMore={employee.hasMore}/></section></BrokeragePortalFrame>;
  }
  if(page===1&&!result.hasMore&&result.items.length===1)redirect("/partner/brokerage/"+encodeURIComponent(result.items[0].brokerageId));
  if(page===1&&!result.hasMore&&result.items.length===0){
    const pending=await readOwnPendingActivation();
    if(pending){
      async function complete(){"use server";const done=await confirmBrokerageActivation(pending!);redirect(done?`/partner/brokerage/${pending}`:`/partner/brokerage/${pending}/activate?error=1`);}
      return <BrokeragePortalFrame><CompleteAuthorizedEntry complete={complete}/></BrokeragePortalFrame>;
    }
  }
  return <BrokeragePortalFrame>
    <PortalHeading title="کارگزاری‌های من" description="کارگزاری‌های مجاز برای مدیریت شما"/>
    <section className="brokerage-section">
      {result.items.length===0?<PortalEmpty title="در این صفحه کارگزاری فعالی وجود ندارد." icon="home"/>:
        <div className="brokerage-live-grid">{result.items.map(partner=><article key={partner.brokerageId} className="brokerage-live-card">
          <strong>{brokerageIdentityText(partner.name,"کارگزاری")}</strong><span className="brokerage-badge brokerage-badge--success">مدیریت فعال</span>
          <Link className="brokerage-live-action" href={`/partner/brokerage/${partner.brokerageId}`}>ورود به پنل <LeftArrow/></Link>
        </article>)}</div>}
      <PortalPager base="/partner/brokerage" page={page} hasMore={result.hasMore}/>
    </section>
  </BrokeragePortalFrame>;
}
