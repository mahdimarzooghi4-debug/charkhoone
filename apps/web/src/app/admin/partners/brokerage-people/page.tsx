import { adminUserDigits } from "@/lib/adminUserDisplay";
import Link from "next/link";
import { formatPartnerCode } from "@/lib/adminPartnerDirectory";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { brokeragePeopleEnabled,brokerageAgreementGrantEnabled,readBrokerageAgreementGrant, readBrokeragePeople, readManagerPreflight, type BrokerageAction, type BrokeragePeople } from "@/lib/adminBrokeragePeople";
import { PilotApiError } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import { AccountPicker, readAccountSelection } from "../AccountPicker";
type Query=Record<string,string|string[]|undefined>;
function first(v:Query[string]) {return Array.isArray(v)?v[0]:v;}
export default async function BrokeragePeoplePage({searchParams}:{searchParams:Promise<Query>}) {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const q=await searchParams; const partner=first(q.partner);
  if (!brokeragePeopleEnabled() || !isUuid(partner)) return <section className="admin-users admin-users--staff-management" dir="rtl"><h1>مدیریت کارگزاری</h1><p role="alert">این بخش در دسترس نیست.</p></section>;
  const parsed=Number(first(q.page)??"1"); const page=Number.isSafeInteger(parsed)&&parsed>=1&&parsed<=10000?parsed:1;
  let data:BrokeragePeople|undefined; try{data=await readBrokeragePeople(partner,page);}catch{}
  const scopedId=first(q.provisioningId);
  const account=data?await readAccountSelection(first(q.search),first(q.subject),first(q.accountPage),scopedId!==undefined?{id:scopedId,kind:"brokerages",partner}:undefined,{kind:"brokerages",partner}):undefined;
  const href=`/admin/partners/brokerage-people?partner=${partner}`;
  const activationReady=process.env.CHARKHOONE_BROKERAGE_ACTIVATION_WEB_ENABLED==="true";
  const prepared=data?.items.some(row=>row.role==="manager");
  const managerRow=data?.items.find(row=>row.role==="manager"&&!row.isActive);
  const form=(action:BrokerageAction,label:string,user?:string,disabled=false)=> <form className="admin-permission-action" action="/admin/api/partners/brokerage-people" method="post">
    <input type="hidden" name="partner" value={partner}/><input type="hidden" name="action" value={action}/>
    {user?<input type="hidden" name="userId" value={user}/>:null}{(action==="agreement-grant"||action==="agreement-revoke")&&<label><input type="checkbox" required name="confirm" value="true"/> تغییر دسترسی مشاهده توافق‌ها را تأیید می‌کنم</label>}<button className={action==="revoke"||action==="suspend"||action==="agreement-revoke"?"admin-flow-button admin-flow-button--secondary admin-user-danger":"admin-flow-button admin-flow-button--primary"} type="submit" disabled={disabled}>{label}</button></form>;
  const checks=await Promise.all((data?.items??[]).map(async row=>{
    if(row.role!=="manager"||row.isActive||data?.partner.isActive)return null;
    const [account,role]=await Promise.all([readManagerPreflight(partner,row.userId,"account-state").catch(()=>null),readManagerPreflight(partner,row.userId,"role-state").catch(()=>null)]);
    return {userId:row.userId,account:account?.accountState,role:role?.roleState};
  }));
  const agreementGrants=await Promise.all((data?.items??[]).map(async row=>{
    if(row.role!=="manager"||!row.isActive||!brokerageAgreementGrantEnabled())return null;
    try{return {userId:row.userId,grant:await readBrokerageAgreementGrant(partner,row.userId),error:false};}catch(e){return {userId:row.userId,grant:null,error:!(e instanceof PilotApiError&&e.status===404)};}
  }));
  return <section className="admin-users admin-users--staff-management admin-partner-people-workspace admin-brokerage-people-workspace" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>مدیریت کارگزاری</h1><p>{data?.partner.name??"اطلاعات مجموعه در دسترس نیست"} · کد همکاری: <bdi>{adminUserDigits(formatPartnerCode(data?.partner.partnerCode,"brokerages"))}</bdi></p></div><Link className="admin-flow-button admin-flow-button--secondary" href="/admin/partners?kind=brokerages">بازگشت به همکاران <span dir="ltr" aria-hidden="true">‹</span></Link></header>
    {first(q.result)==="saved"?<p className="admin-flow-notice" role="status">عملیات با موفقیت ثبت شد.</p>:null}
    {first(q.result)==="error"?<p role="alert">درخواست تأیید نشد.</p>:null}
    {data?<><section className="admin-users__create admin-flow-card"><div className="admin-flow-card__heading"><div><h2>راه‌اندازی کارگزاری</h2><p>وضعیت مجموعه و اقدام بعدی</p></div><span className={"admin-users__status "+(data.partner.isActive?"admin-users__status--active":"admin-users__status--pending")}>{data.partner.isActive?"فعال":"در انتظار راه‌اندازی"}</span></div>
      <ol className="admin-users__steps" aria-label="مراحل فعال‌سازی کارگزاری"><li data-done={true}>ثبت مجموعه</li><li data-done={!!prepared}>معرفی مدیر</li><li data-done={data.activationState==="pending"||data.activationState==="consumed"}>صدور مجوز اولیه</li><li data-done={data.partner.isActive}>فعال‌سازی توسط مدیر</li></ol>
      <div className="admin-flow-actions">
        {data.activationState==="pending"&&activationReady?<Link className="admin-flow-button admin-flow-button--primary" href={`/partner/brokerage/${partner}/activate`}>صفحه فعال‌سازی مدیر <span dir="ltr" aria-hidden="true">‹</span></Link>:null}
        {data.activationState==="pending"&&!activationReady?<p>صفحه فعال‌سازی مدیر هنوز در دسترس نیست.</p>:null}
        {!data.partner.isActive&&!data.activationState&&managerRow?form("authorize","صدور مجوز اولیه",managerRow.userId,!activationReady||!checks.some(c=>c?.userId===managerRow.userId&&c.account==="enabled"&&c.role==="assigned")):null}
        {data.partner.isActive||data.activationState==="pending"?form("suspend","تعلیق کارگزاری"):null}
        <Link className="admin-flow-button admin-flow-button--secondary" href={href}>بررسی دوباره وضعیت</Link>
        <Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/partners/brokerage-resources?partner="+partner}>مشاهده منابع و سود</Link>
      </div>
      {!data.partner.isActive&&!data.activationState&&managerRow&&!checks.some(c=>c?.userId===managerRow.userId&&c.account==="enabled"&&c.role==="assigned")?<p className="admin-flow-muted">برای صدور مجوز اولیه، ابتدا حساب مدیر و سمت او باید تأیید شده باشد.</p>:null}
      {data.activationState==="pending"?<p className="admin-flow-muted">مدیر مجموعه باید از حساب شخصی خود وارد شود و فعال‌سازی را تأیید کند.</p>:null}</section>
      {account&&(!prepared||data.partner.isActive||account.scopedId)?<AccountPicker selection={account} target="brokerage" kind="brokerages" partner={partner}/>:null}
      {account?.userId&&(!prepared||data.partner.isActive)?<section className="admin-users__create admin-flow-card"><h2>معرفی حساب انتخاب‌شده</h2>{!data.partner.isActive?form("prepare-manager","آماده‌سازی مدیر اولیه",account.userId):null}{account.scopedId===undefined?form("preclear","معرفی کارمند",account.userId):null}</section>:null}
      <section className="admin-users__create"><h2>عضویت‌های ثبت‌شده</h2><div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>کاربر</th><th>نقش</th><th>وضعیت</th><th>عملیات</th></tr></thead><tbody>
      {data.items.map(row=>{const check=checks.find(x=>x?.userId===row.userId);const permission=agreementGrants.find(x=>x?.userId===row.userId);return <tr key={row.userId}><td>{adminUserDigits(row.name||"نام ثبت‌شده در دسترس نیست")}</td><td>{row.role==="manager"?"مدیر کارگزاری":row.role==="viewer"?"کارمند کارگزاری (مشاهده)":row.role==="operations"?"کارمند کارگزاری (عملیات)":"نقش تعیین نشده"}</td><td>{row.isActive?"فعال":"غیرفعال"}</td><td>
        {row.role==="manager"?<>{check?<p className="admin-flow-muted">حساب: {check.account==="enabled"?"فعال":check.account==="disabled"?"غیرفعال":check.account==="missing"?"یافت نشد":"نامشخص"}؛ نقش: {check.role==="assigned"?"ثبت‌شده":check.role==="not_assigned"?"ثبت نشده":"نامشخص"}</p>:null}
        {check?.role==="not_assigned"?<p className="admin-flow-muted">سمت مدیر هنوز ثبت نشده است.</p>:null}
        {row.isActive||(data.activationState==="pending"&&data.activationUserId===row.userId)?form("revoke","لغو دسترسی مدیر",row.userId):null}{process.env.CHARKHOONE_ADMIN_BROKERAGE_DOCUMENTARY_ENABLED==="true"&&<Link className="admin-flow-button admin-flow-button--secondary" href={`/admin/partners/brokerage-evidence?partner=${partner}&manager=${row.userId}`}>مجوز و مستندات دریافت و پرداخت</Link>}{permission?(permission.error?<p>وضعیت مجوز توافق‌ها در دسترس نیست.</p>:permission.grant?.revokedAtUtc?<p>مجوز مشاهده توافق‌ها لغو شده است.</p>:permission.grant?form("agreement-revoke","لغو مشاهده توافق‌های مالی",row.userId):form("agreement-grant","اعطای مشاهده توافق‌های مالی",row.userId)):null}</>:null}</td></tr>;})}
      {data.items.length===0?<tr><td colSpan={4}>عضوی ثبت نشده است.</td></tr>:null}</tbody></table></div>
      <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>{page>1?<Link href={href+`&page=${page-1}`}>صفحه قبل</Link>:null}{data.hasMore&&page<10000?<Link href={href+`&page=${page+1}`}>صفحه بعد</Link>:null}</footer></section>
    </>:<p role="alert">دریافت اطلاعات واقعی ناموفق بود.</p>}
    <p className="admin-flow-muted">مجوز مشاهده توافق‌ها شامل اختیار دریافت، انتقال یا تسویه وجوه نیست.</p>
  </section>;
}
