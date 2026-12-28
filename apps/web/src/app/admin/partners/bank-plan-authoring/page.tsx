import Link from "next/link";
import {notFound} from "next/navigation";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {listPartners,readPartner,type PartnerPage} from "@/lib/adminPartnerDirectory";
import {randomUUID} from "node:crypto";
import {isUuid} from "@/lib/adminPartnerPeople";
import {bankPlanGrantWebEnabled,readBankPlanGrant,bankBrokerageRelationshipWebEnabled,readBankBrokerageRelationships,type BankBrokerageRelationship} from "@/lib/adminBankPlanAuthoring";

export const dynamic="force-dynamic";
export default async function BankPlanGrantPage({searchParams}:{searchParams:Promise<{partner?:string;result?:string;brokeragePage?:string;relationshipResult?:string}>}){
  if(!bankPlanGrantWebEnabled()||(await readAdminPanelAccess()).mode!=="admin")notFound();
  const {partner,result,brokeragePage,relationshipResult}=await searchParams;
  if(!isUuid(partner))notFound();
  let grant:Awaited<ReturnType<typeof readBankPlanGrant>>|undefined;
  let bank:string|undefined;
  try{const entry=await readPartner("banks",partner);if(entry.id!==partner||!entry.name)notFound();bank=entry.name;grant=await readBankPlanGrant(partner);}catch{/* Fail closed */}
  const relationshipEnabled=bankBrokerageRelationshipWebEnabled()&&!!bank;
  const parsedPage=Number(brokeragePage??"1");
  const directoryPage=Number.isSafeInteger(parsedPage)&&parsedPage>=1&&parsedPage<=10000?parsedPage:1;
  let relationships:BankBrokerageRelationship[]|undefined,directory:PartnerPage|undefined;
  if(relationshipEnabled){
    try{
      relationships=await readBankBrokerageRelationships(partner);
      const response=await listPartners("brokerages",directoryPage);
      if(response.page===directoryPage&&response.pageSize===25&&typeof response.hasMore==="boolean"&&Array.isArray(response.items)&&response.items.length<=25&&
         response.items.every(x=>isUuid(x.id)&&typeof x.name==="string"&&x.name.trim().length>0&&x.name.length<=120&&typeof x.isActive==="boolean")&&new Set(response.items.map(x=>x.id)).size===response.items.length)directory=response;
    }catch{/* No synthetic choices. */}
  }
  const eligible=(directory?.items??[]).filter(x=>x.isActive&&!relationships?.some(r=>r.brokerageId===x.id));
  const relationshipUrl="/admin/partners/bank-plan-authoring?partner="+partner;
  return <section className="admin-users admin-users--staff-management" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>دسترسی مدیریت طرح‌ها</h1>{bank&&<p>{bank}</p>}</div>
      <Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/partners/people?kind=banks&partner="+partner}>بازگشت به مدیران بانک <span dir="ltr" aria-hidden="true">‹</span></Link></header>
    {result==="saved"&&<p role="status" className="admin-users__notice">دسترسی ذخیره شد.</p>}
    {result==="error"&&<p role="alert" className="admin-users__notice admin-users__notice--error">نتیجه تغییر دسترسی مشخص نیست. وضعیت را بررسی کنید.</p>}
    <section className="admin-users__create"><h2>ایجاد و انتشار طرح‌های عمومی بانک</h2>
      <p>این اختیار فقط به مدیر فعلی همین بانک تعلق دارد و اختیار پرداخت یا تأیید پرونده ایجاد نمی‌کند.</p>
      {!grant?<p role="alert">وضعیت دسترسی در دسترس نیست.</p>:grant.state==="revoked"?<p>دسترسی لغو شده است. مدیر را دوباره معرفی کنید.</p>:<>
        <p>وضعیت: {grant.state==="active"?"مجاز":"ثبت نشده"}</p>
        <form action="/admin/api/partners/bank-plan-authoring" method="post" className="admin-users__create-form">
          <input type="hidden" name="partner" value={partner}/><input type="hidden" name="nomination" value={grant.nominationId}/>
          <input type="hidden" name="action" value={grant.state==="active"?"revoke":"grant"}/>
          <label><input type="checkbox" name="confirm" value="true" required/> تغییر دسترسی مدیر را تأیید می‌کنم</label>
          <button type="submit">{grant.state==="active"?"لغو دسترسی":"فعال‌کردن دسترسی طرح‌ها"}</button>
        </form></>}
    </section>
    {relationshipEnabled&&<section className="admin-users__create"><h2>کارگزاری‌های مجاز برای طرح‌های این بانک</h2>
      <p>این اختیار فقط تعیین کارگزاری مقصد هر نسخه طرح است؛ مجوز پرداخت یا انتقال پول نیست.</p>
      {relationshipResult==="saved"&&<p role="status">ارتباط بانک و کارگزاری ثبت شد.</p>}
      {relationshipResult==="error"&&<p role="alert">ثبت ارتباط تأیید نشد. وضعیت را بررسی کنید.</p>}
      {!relationships?<p role="alert">فهرست ارتباط‌های مجاز در دسترس نیست.</p>:<>
        {relationships.length===0?<p>هنوز کارگزاری مجاز تعیین نشده است.</p>:relationships.map(r=><form key={r.relationshipId} action="/admin/api/partners/bank-brokerage-relationship" method="post" className="admin-users__create-form">
          <strong>{r.name}{!r.brokerageActive?" (کارگزاری غیرفعال)":""}</strong>
          <input type="hidden" name="partner" value={partner}/><input type="hidden" name="relationship" value={r.relationshipId}/>
          <input type="hidden" name="brokerage" value={r.brokerageId}/><input type="hidden" name="action" value="revoke"/>
          <input type="hidden" name="page" value={directoryPage}/>
          <label><input type="checkbox" name="confirm" value="true" required/> لغو مجوز انتخاب کارگزاری برای نسخه‌های جدید را تأیید می‌کنم</label>
          <button type="submit">لغو ارتباط</button>
        </form>)}
        {!directory?<p role="alert">فهرست کارگزاری‌ها در دسترس نیست.</p>:<>
          {eligible.length===0?<p>در این صفحه کارگزاری فعال دیگری برای انتخاب وجود ندارد.</p>:<form action="/admin/api/partners/bank-brokerage-relationship" method="post" className="admin-users__create-form">
            <input type="hidden" name="partner" value={partner}/><input type="hidden" name="relationship" value={randomUUID()}/>
            <input type="hidden" name="action" value="grant"/><input type="hidden" name="page" value={directoryPage}/>
            <label>کارگزاری فعال <select name="brokerage" required defaultValue=""><option value="">انتخاب کنید</option>{eligible.map(b=><option key={b.id} value={b.id}>{b.name}</option>)}</select></label>
            <label><input type="checkbox" name="confirm" value="true" required/> اجازه انتخاب این کارگزاری برای طرح‌های همین بانک را تأیید می‌کنم</label>
            <button type="submit">ثبت ارتباط مجاز</button>
          </form>}
          <nav aria-label="صفحات کارگزاری‌ها">{directoryPage>1&&<Link href={relationshipUrl+"&brokeragePage="+(directoryPage-1)}>صفحه قبل</Link>} <span>صفحه {directoryPage.toLocaleString("fa-IR")}</span> {directory.hasMore&&directoryPage<10000&&<Link href={relationshipUrl+"&brokeragePage="+(directoryPage+1)}>صفحه بعد</Link>}</nav>
        </>}
      </>}
      <p>لغو ارتباط، مقصد قراردادهای پذیرفته‌شده قبلی را تغییر نمی‌دهد.</p>
    </section>}
  </section>;
}
