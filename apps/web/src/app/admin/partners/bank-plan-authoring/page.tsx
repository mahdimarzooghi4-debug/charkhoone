import Link from "next/link";
import {notFound} from "next/navigation";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {readPartner} from "@/lib/adminPartnerDirectory";
import {isUuid} from "@/lib/adminPartnerPeople";
import {bankPlanGrantWebEnabled,readBankPlanGrant} from "@/lib/adminBankPlanAuthoring";

export const dynamic="force-dynamic";
export default async function BankPlanGrantPage({searchParams}:{searchParams:Promise<{partner?:string;result?:string}>}){
  if(!bankPlanGrantWebEnabled()||(await readAdminPanelAccess()).mode!=="admin")notFound();
  const {partner,result}=await searchParams;
  if(!isUuid(partner))notFound();
  let grant:Awaited<ReturnType<typeof readBankPlanGrant>>|undefined;
  let bank:string|undefined;
  try{const entry=await readPartner("banks",partner);if(entry.id!==partner||!entry.name)notFound();bank=entry.name;grant=await readBankPlanGrant(partner);}catch{/* Fail closed */}
  return <section className="admin-users admin-users--staff-management" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>اختیار مدیریت طرح‌ها</h1>{bank&&<p>{bank}</p>}</div>
      <Link href={"/admin/partners/people?kind=banks&partner="+partner}>← بازگشت به مدیران بانک</Link></header>
    {result==="saved"&&<p role="status" className="admin-users__notice">تغییر اختیار تأیید شد.</p>}
    {result==="error"&&<p role="alert" className="admin-users__notice admin-users__notice--error">تغییر اختیار تأیید نشد.</p>}
    <section className="admin-users__create"><h2>ایجاد و انتشار طرح‌های عمومی بانک</h2>
      <p>این اختیار فقط به مدیر فعلی همین بانک تعلق دارد و اختیار پرداخت یا تأیید پرونده ایجاد نمی‌کند.</p>
      {!grant?<p role="alert">وضعیت اختیار قابل مشاهده نیست.</p>:grant.state==="revoked"?<p>اختیار لغو شده است. معرفی و ثبت اختیار جدید لازم است.</p>:<>
        <p>وضعیت: {grant.state==="active"?"مجاز":"ثبت نشده"}</p>
        <form action="/admin/api/partners/bank-plan-authoring" method="post" className="admin-users__create-form">
          <input type="hidden" name="partner" value={partner}/><input type="hidden" name="nomination" value={grant.nominationId}/>
          <input type="hidden" name="action" value={grant.state==="active"?"revoke":"grant"}/>
          <label><input type="checkbox" name="confirm" value="true" required/> تأیید صریح تغییر اختیار مدیر بانک</label>
          <button type="submit">{grant.state==="active"?"لغو اختیار":"ثبت اختیار مدیریت طرح‌ها"}</button>
        </form></>}
    </section>
  </section>;
}
