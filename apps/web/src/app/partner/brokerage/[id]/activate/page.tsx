import { headers } from "next/headers";
import { notFound,redirect } from "next/navigation";
import { brokerageId } from "@/lib/brokeragePortalData";
import { brokerageAuthorization } from "@/lib/brokerageWebTransport";
import { confirmBrokerageActivation } from "../../portalApi";
import { BrokeragePortalFrame,PortalHeading } from "../../BrokeragePortalFrame";
export const dynamic="force-dynamic";
export default async function BrokerageActivation({params,searchParams}:{params:Promise<{id:string}>;searchParams:Promise<{error?:string}>}){
 const {id}=await params;const h=await headers();
 if(!brokerageId(id)||process.env.CHARKHOONE_BROKERAGE_ACTIVATION_WEB_ENABLED!=="true"||process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED!=="true"||!brokerageAuthorization(true,false,h.get("authorization"),h.get("x-forwarded-access-token")))notFound();
 async function confirm(form:FormData){"use server";if(form.get("confirm")!=="yes"||form.getAll("confirm").length!==1)notFound();const done=await confirmBrokerageActivation(id);redirect(done?`/partner/brokerage/${id}`:`/partner/brokerage/${id}/activate?error=1`);}
 return <BrokeragePortalFrame><PortalHeading title="فعال‌سازی حساب کارگزاری" description="فقط پس از معرفی و تأیید مدیر مرکزی"/><section className="brokerage-live-card"><p>اگر برای حساب شما مجوز صادر شده است، فعال‌سازی را تأیید کنید.</p>{(await searchParams).error==="1"&&<p role="alert">فعال‌سازی تأیید نشد. وضعیت حساب را با مدیریت مرکزی بررسی کنید.</p>}<form action={confirm}><label><input type="checkbox" name="confirm" value="yes" required/> فعال‌سازی همین حساب را تأیید می‌کنم</label><button type="submit" className="brokerage-live-action">فعال‌سازی</button></form></section></BrokeragePortalFrame>;
}
