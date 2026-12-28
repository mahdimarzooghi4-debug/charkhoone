import Link from "next/link";
import {notFound} from "next/navigation";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {readPartner} from "@/lib/adminPartnerDirectory";
import {isUuid} from "@/lib/adminPartnerPeople";
import {organizationPlanAcceptanceGrantWebEnabled,readOrganizationPlanAcceptanceGrant} from "@/lib/adminOrganizationPlanAcceptance";

export const dynamic="force-dynamic";
export default async function OrganizationPlanAcceptanceGrantPage({searchParams}:{searchParams:Promise<{partner?:string;result?:string}>}){
  if(!organizationPlanAcceptanceGrantWebEnabled()||(await readAdminPanelAccess()).mode!=="admin")notFound();
  const {partner,result}=await searchParams;
  if(!isUuid(partner))notFound();
  let grant:Awaited<ReturnType<typeof readOrganizationPlanAcceptanceGrant>>|undefined;
  let organization:string|undefined;
  try{const entry=await readPartner("organizations",partner);if(entry.id!==partner||!entry.name)notFound();organization=entry.name;grant=await readOrganizationPlanAcceptanceGrant(partner);}catch{/* Fail closed */}
  return <section className="admin-users admin-users--staff-management" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>دسترسی پذیرش طرح سازمان</h1>{organization&&<p>{organization}</p>}</div>
      <Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/partners/people?kind=organizations&partner="+partner}>بازگشت به مدیران سازمان <span dir="ltr" aria-hidden="true">‹</span></Link></header>
    {result==="saved"&&<p role="status" className="admin-users__notice">دسترسی ذخیره شد.</p>}
    {result==="error"&&<p role="alert" className="admin-users__notice admin-users__notice--error">نتیجه تغییر دسترسی مشخص نیست. وضعیت را بررسی کنید.</p>}
    <section className="admin-users__create"><h2>پذیرش طرح بانکی و تعیین سهم پرداخت</h2>
      <p>این اختیار فقط به مدیر فعلی همین سازمان تعلق دارد؛ ثبت پذیرش طرح به معنی انتقال وجه یا تأیید پرداخت نیست.</p>
      {!grant?<p role="alert">وضعیت دسترسی در دسترس نیست.</p>:grant.state==="revoked"?<p>دسترسی لغو شده است. مدیر را دوباره معرفی کنید.</p>:<>
        <p>وضعیت: {grant.state==="active"?"مجاز":"ثبت نشده"}</p>
        <form action="/admin/api/partners/organization-plan-acceptance" method="post" className="admin-users__create-form">
          <input type="hidden" name="partner" value={partner}/><input type="hidden" name="nomination" value={grant.nominationId}/>
          <input type="hidden" name="action" value={grant.state==="active"?"revoke":"grant"}/>
          <label><input type="checkbox" name="confirm" value="true" required/> تغییر دسترسی مدیر را تأیید می‌کنم</label>
          <button type="submit">{grant.state==="active"?"لغو دسترسی":"فعال‌کردن دسترسی پذیرش طرح"}</button>
        </form></>}
    </section>
  </section>;
}
