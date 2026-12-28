import { manualReviewUiReady } from "@/lib/bankManualReview";
import { bankPlanGrantWebEnabled, readBankPlanGrant } from "@/lib/adminBankPlanAuthoring";
import {organizationPaymentEvidenceGrantWebEnabled} from "@/lib/adminOrganizationPaymentEvidence";
import {organizationPlanAcceptanceGrantWebEnabled} from "@/lib/adminOrganizationPlanAcceptance";
import { planGrantLinkScope, planGrantDiscoveryLink } from "@/lib/bankOperationalGrantData";
import { bankOperationalGrantEnabled, readBankOperationalGrant, type BankOperationalCapability, type BankOperationalGrant } from "@/lib/bankOperationalGrant";
import { adminUserDigits } from "@/lib/adminUserDisplay";
import Link from "next/link";
import { formatPartnerCode, readPartner, type PartnerEntry } from "@/lib/adminPartnerDirectory";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { AccountPicker, readAccountSelection } from "../AccountPicker";
import { randomUUID } from "node:crypto";
import { PilotApiError } from "@/lib/pilotOperations";
import type {BankAdminCapability,BankAdminGrant,BankAdminGrantAction} from "@/lib/bankAdminGrantData";
import { bankAdminGrant,bankGrantWebEnabled,organizationAdminGrant,organizationGrantWebEnabled,organizationBeneficiaryGrantWebEnabled,currentManager, isPeopleKind, isUuid, peopleWebEnabled, staffDelegation, staffNominations, type Delegation, type Nomination, type NominationPage, type PeopleAction } from "@/lib/adminPartnerPeople";

type Query = Record<string, string | string[] | undefined>;
function first(value: Query[string]) { return Array.isArray(value) ? value[0] : value; }
function missing(error: unknown) { return error instanceof PilotApiError && error.status === 404; }
function Unavailable() { return <p role="alert">اطلاعات در دسترس نیست.</p>; }

export default async function PeoplePage({ searchParams }: { searchParams: Promise<Query> }) {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const q = await searchParams;
  const kind = first(q.kind), partner = first(q.partner);
  if (!peopleWebEnabled() || !isPeopleKind(kind) || !isUuid(partner))
    return <section className="admin-users admin-users--staff-management admin-partner-people-workspace" dir="rtl"><h1>مدیریت مدیران و کارکنان</h1><Unavailable /><Link href="/admin/partners">بازگشت</Link></section>;
  const parsedPage = Number(first(q.page) ?? "1");
  const page = Number.isSafeInteger(parsedPage) && parsedPage >= 1 && parsedPage <= 10000 ? parsedPage : 1;
  let selectedPartner: PartnerEntry | undefined;
  try { selectedPartner = await readPartner(kind, partner); } catch { /* No UUID shown as partner code. */ }
  let manager: Nomination | undefined, staff: NominationPage | undefined, grant: Delegation | undefined;
  let managerError = false, grantError = false;
  try { manager = await currentManager(kind, partner); } catch (e) { managerError = !missing(e); }
  try { staff = await staffNominations(kind, partner, page); } catch { /* No fixture fallback. */ }
  if (manager) {
    try { grant = await staffDelegation(kind, partner, manager.id); } catch (e) { grantError = !missing(e); }
  }
  let bankSummary:BankAdminGrant|undefined,bankRequests:BankAdminGrant|undefined;
  let bankSummaryError=false,bankRequestsError=false;
  const bankGrantVisible=kind==="banks"&&bankGrantWebEnabled();
  if(bankGrantVisible&&manager){
    try{bankSummary=await bankAdminGrant(partner,manager.id,manager.userId,"summary");}catch(e){bankSummaryError=!missing(e);}
    try{bankRequests=await bankAdminGrant(partner,manager.id,manager.userId,"request-references");}catch(e){bankRequestsError=!missing(e);}
  }
  const operationalCapabilities: {capability:BankOperationalCapability;title:string;description:string}[] = [
    {capability:"manual-review",title:"بررسی درخواست‌ها",description:"بررسی درخواست‌های مجاز همین بانک؛ مستقل از مشاهده و مستند پرداخت."},
    {capability:"funding-evidence",title:"ثبت رسید بانکی",description:"ثبت رسید پرداخت‌های انجام‌شده خارج از پنل؛ بدون تأیید پرداخت."},
  ];
  const selectedManager=manager;
  const operationalGrants = kind==="banks"&&selectedManager ? await Promise.all(operationalCapabilities.filter(item=>bankOperationalGrantEnabled(item.capability)&&(item.capability!=="manual-review"||manualReviewUiReady())).map(async item=>{
    let data:BankOperationalGrant|undefined,failed=false;
    if(!selectedPartner||!isUuid(selectedPartner.id)||selectedPartner.id.toLowerCase()!==partner.toLowerCase()||typeof selectedPartner.bankId!=="string"||!selectedPartner.bankId.trim()||!isUuid(selectedManager.partnerId)||selectedManager.partnerId.toLowerCase()!==partner.toLowerCase()||selectedManager.cancelledAtUtc!==null)failed=true;
    else try{data=await readBankOperationalGrant(partner,selectedManager.id,selectedManager.userId,selectedPartner.bankId,item.capability);}catch(e){failed=!missing(e);}
    return {...item,data,failed};
  })) : [];
  const planGrantEnabled=bankPlanGrantWebEnabled();
  let planGrant:Awaited<ReturnType<typeof readBankPlanGrant>>|undefined;
  if(planGrantLinkScope(planGrantEnabled,kind,partner,selectedPartner,manager)){
    try{planGrant=await readBankPlanGrant(partner);}catch{/* fail closed on stale or denied grant */}
  }
  const planGrantLink=planGrantDiscoveryLink(planGrantEnabled,kind,partner,selectedPartner,manager,planGrant);
  let orgGrant:{authorizedAtUtc:string;revokedAtUtc:string|null}|undefined;let orgGrantError=false;
  const orgGrantVisible=kind==="organizations"&&organizationGrantWebEnabled();
  if(orgGrantVisible&&manager){try{orgGrant=await organizationAdminGrant(partner,manager.id,manager.userId);}catch(e){orgGrantError=!missing(e);}}
  let beneficiaryGrant:{authorizedAtUtc:string;revokedAtUtc:string|null}|undefined;let beneficiaryGrantError=false;
  const beneficiaryGrantVisible=kind==="organizations"&&organizationBeneficiaryGrantWebEnabled();
  if(beneficiaryGrantVisible&&manager){try{beneficiaryGrant=await organizationAdminGrant(partner,manager.id,manager.userId,true);}catch(e){beneficiaryGrantError=!missing(e);}}
  const scopedId = first(q.provisioningId);
  const account = await readAccountSelection(first(q.search), first(q.subject), first(q.accountPage),
    scopedId !== undefined ? {id:scopedId,kind,partner} : undefined,{kind,partner});
  const retry = first(q.nominationId);
  const retryAction = first(q.retryAction);
  const newId = (action: PeopleAction) => retryAction === action && isUuid(retry) ? retry : randomUUID();
  const url = `/admin/partners/people?kind=${kind}&partner=${partner}`;
  const hidden = (action: PeopleAction, id: string) => <>
    <input type="hidden" name="kind" value={kind} /><input type="hidden" name="partner" value={partner} />
    <input type="hidden" name="action" value={action} /><input type="hidden" name="nominationId" value={id} />
  </>;
  const nomineeForm = (action: "manager-nominate" | "staff-nominate", label: string) =>
    <form action="/admin/api/partners/people" method="post" className="admin-users__create-form">
      {hidden(action, newId(action))}
      {account.userId ? <input type="hidden" name="userId" value={account.userId} /> : null}
      <button type="submit" disabled={!account.userId||(action==="manager-nominate"&&account.scopedStaff)}>{label}</button>
    </form>;
  const cancelForm = (action: "manager-cancel" | "staff-cancel" | "revoke", id: string, label: string) =>
    <form action="/admin/api/partners/people" method="post">{hidden(action,id)}<button className="admin-users__toggle admin-user-danger" type="submit">{label}</button></form>;

  const bankGrantForm=(action:BankAdminGrantAction,id:string,label:string,disabled:boolean=false)=>
    <form action="/admin/api/partners/people" method="post" className="admin-users__create-form">
      {hidden(action,id)}
      <label><input type="checkbox" name="confirm" value="true" required disabled={disabled}/> این تغییر را تأیید می‌کنم</label>
      <button className={action.endsWith("-revoke")?"admin-user-danger":undefined} type="submit" disabled={disabled}>{label}</button>
    </form>;
  const bankGrantPanel=(capability:BankAdminCapability,data:BankAdminGrant|undefined,failed:boolean,title:string)=>{
    const prefix=capability==="summary"?"bank-summary":"bank-requests";
    const grantAction=(prefix+"-grant") as BankAdminGrantAction,revokeAction=(prefix+"-revoke") as BankAdminGrantAction;
    return <div><h3>{title}</h3>
      {failed?<Unavailable/>:data?<><p>وضعیت: {data.revokedAtUtc?"لغوشده":"مجاز"}</p>
        {!data.revokedAtUtc&&manager?bankGrantForm(revokeAction,manager.id,"لغو مجوز"): <small>برای دسترسی جدید، مدیر را دوباره معرفی کنید.</small>}</>
      :manager?<><p>دسترسی فعال نیست.</p>
        {bankGrantForm(grantAction,manager.id,"فعال‌کردن دسترسی مشاهده",capability==="request-references"&&(!bankSummary||!!bankSummary.revokedAtUtc))}</>:null}
    </div>;
  };

  return <section className="admin-users admin-users--staff-management admin-partner-people-workspace" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>مدیران و کارکنان {kind === "banks" ? "بانک" : "سازمان"}</h1>
      <p>{selectedPartner?.name ?? "مجموعه انتخاب‌شده"} · کد همکاری: <bdi>{adminUserDigits(formatPartnerCode(selectedPartner?.partnerCode,kind))}</bdi></p></div><Link className="admin-flow-button admin-flow-button--secondary" href={`/admin/partners?kind=${kind}`}>بازگشت به همکاران <span dir="ltr" aria-hidden="true">‹</span></Link></header>
    <p className="admin-people-note">فقط حساب‌های آماده همین مجموعه نمایش داده می‌شوند.</p>
    <AccountPicker selection={account} target="people" kind={kind} partner={partner} />
    {first(q.result) === "saved" ? <p role="status" className="admin-users__notice">تغییرات ذخیره شد.</p> : null}
    {first(q.result) === "error" ? <p role="alert" className="admin-users__notice admin-users__notice--error">نتیجه تغییر مشخص نیست. وضعیت را بررسی کنید.</p> : null}
    <section className="admin-users__create admin-people-manager"><h2>مدیر مجموعه</h2>
      {managerError ? <Unavailable /> : manager ? <>
        <div className="admin-manager-summary"><div className="admin-manager-identity"><span className="admin-manager-avatar" aria-hidden="true">✓</span><div><strong>{adminUserDigits(account.displayNames[manager.userId]||"مدیر منصوب‌شده")}</strong><small>مدیر مجموعه</small></div><span className="admin-users__status admin-users__status--active">معرفی‌شده</span></div>{cancelForm("manager-cancel", manager.id, "لغو معرفی مدیر")}</div>
        <div className="admin-partner-access-box"><h3>دسترسی‌های مدیریت کارکنان</h3>
        {grantError ? <Unavailable /> : grant ? <>
          <div className="admin-permission-chips">{[["مشاهده",grant.canList],["معرفی",grant.canNominate],["لغو معرفی",grant.canCancel]].map(([label,allowed])=><span key={String(label)} data-allowed={Boolean(allowed)&&!grant.revokedAtUtc}>{Boolean(allowed)&&!grant.revokedAtUtc?"✓":"–"} {label}</span>)}</div>
          {!grant.revokedAtUtc ? cancelForm("revoke", manager.id, "لغو دسترسی") : <small>برای دسترسی جدید، مدیر را دوباره معرفی کنید.</small>}
        </> : <form action="/admin/api/partners/people" method="post" className="admin-users__create-form">
          {hidden("grant",manager.id)}
          <label><input type="checkbox" name="canList" value="true" /> مشاهده فهرست</label>
          <label><input type="checkbox" name="canNominate" value="true" /> معرفی کارکنان</label>
          <label><input type="checkbox" name="canCancel" value="true" /> لغو معرفی کارکنان</label>
          <button type="submit">ذخیره دسترسی‌ها</button>

        </form>}</div>
      </> : <><p>مدیر در دسترس نیست.</p>{nomineeForm("manager-nominate","معرفی مدیر")}</>}
    </section>
    <div className="admin-people-permissions"><h2>دسترسی‌های مدیر مجموعه</h2><div className="admin-permission-grid" aria-label="دسترسی‌های مدیر مجموعه">{orgGrantVisible&&manager?<section className="admin-users__create"><h2>مجوز مشاهده پنل سازمان</h2><p>این دسترسی فقط برای مشاهده اطلاعات همین سازمان است.</p>{orgGrantError?<p role="alert">وضعیت دسترسی در دسترس نیست.</p>:orgGrant?.revokedAtUtc?<p>مجوز لغو شده است.</p>:<form method="post" action="/admin/api/partners/people">{hidden(orgGrant?"organization-read-revoke":"organization-read-grant",manager.id)}<label><input type="checkbox" name="confirm" value="true" required/> تغییر دسترسی را تأیید می‌کنم</label><button className="admin-users__toggle" type="submit">{orgGrant?"لغو مشاهده پنل سازمان":"اعطای مشاهده پنل سازمان"}</button></form>}</section>:null}
    {beneficiaryGrantVisible&&manager?<section className="admin-users__create"><h2>مدیریت افراد مشمول طرح</h2><p>این اختیار فقط به مدیر فعلی همین سازمان اجازه ثبت و لغو معرفی افراد مشمول طرح‌های اختصاصی را می‌دهد.</p>{beneficiaryGrantError?<p role="alert">وضعیت دسترسی در دسترس نیست.</p>:beneficiaryGrant?.revokedAtUtc?<p>مجوز لغو شده است.</p>:<form method="post" action="/admin/api/partners/people">{hidden(beneficiaryGrant?"organization-beneficiary-revoke":"organization-beneficiary-grant",manager.id)}<label><input type="checkbox" name="confirm" value="true" required/> تغییر دسترسی را تأیید می‌کنم</label><button className="admin-users__toggle" type="submit">{beneficiaryGrant?"لغو مدیریت افراد مشمول":"اعطای مدیریت افراد مشمول"}</button></form>}</section>:null}
    {kind==="organizations"&&manager&&selectedPartner?.id===partner&&organizationPlanAcceptanceGrantWebEnabled()&&<section className="admin-users__create"><h2>پذیرش طرح‌های اختصاصی سازمان</h2><p>دسترسی پذیرش طرح و تعیین سهم پرداخت سازمان را برای مدیر فعلی تنظیم کنید.</p><Link className="admin-users__toggle" href={"/admin/partners/organization-plan-acceptance?partner="+partner}>مدیریت دسترسی پذیرش طرح</Link></section>}
    {kind==="organizations"&&manager&&selectedPartner?.id===partner&&organizationPaymentEvidenceGrantWebEnabled()&&<section className="admin-users__create"><h2>ثبت مستند پرداخت سازمان</h2><p>اختیار مستقل ثبت رسید پرداخت انجام‌شده سازمان، برای بررسی مالی.</p><Link className="admin-users__toggle" href={"/admin/partners/organization-payment-evidence?partner="+partner}>مدیریت دسترسی ثبت پرداخت</Link></section>}
    {bankGrantVisible&&manager?<section className="admin-users__create admin-bank-panel-access">
      <h2>دسترسی به پنل بانک</h2>
      <p>این دسترسی‌ها فقط برای مشاهده اطلاعات همین بانک‌اند؛ تأیید وام، پرداخت و تسویه مجاز نیست.</p>
      <div className="admin-bank-access-grid">{bankGrantPanel("summary",bankSummary,bankSummaryError,"مشاهده طرح‌ها و خلاصه درخواست‌ها")}
      {bankGrantPanel("request-references",bankRequests,bankRequestsError,"مشاهده فهرست درخواست‌های ارسال‌شده به بانک")}</div>
      <p>فقط طرح، تاریخ و وضعیت درخواست قابل مشاهده است؛ اطلاعات شخصی نمایش داده نمی‌شود.</p>
    </section>:null}
    {planGrantLink&&<section className="admin-users__create"><h2>مدیریت طرح‌های بانک</h2><p>دسترسی ایجاد و انتشار طرح‌های این بانک را تعیین کنید.</p><Link className="admin-users__toggle" href={planGrantLink}>مدیریت دسترسی طرح‌ها <span dir="ltr" aria-hidden="true">‹</span></Link></section>}
    {kind==="banks"&&manager&&bankOperationalGrantEnabled("manual-review")&&!manualReviewUiReady()&&<section className="admin-users__create"><h2>بررسی دستی درخواست‌ها</h2><p>بررسی درخواست‌ها هنوز فعال نیست.</p></section>}
    {manager && operationalGrants.length ? <section className="admin-users__create admin-product__operational-grants">
      <h2>دسترسی‌های بانک</h2>
      <p>هر دسترسی فقط برای مدیر فعلی همین بانک فعال می‌شود.</p>
      {operationalGrants.map(item=><div className="admin-product__grant-row" key={item.capability}>
        <div><h3>{item.title}</h3><p>{item.description}</p></div>
        {item.failed ? <Unavailable/> : <>
          <span className={"admin-users__status "+(item.data&&!item.data.revokedAtUtc?"admin-users__status--active":"admin-users__status--limited")}>{item.data?.revokedAtUtc?"لغوشده":item.data?"مجاز":"دسترسی فعال نیست"}</span>
          {item.data?.revokedAtUtc?<small>برای دسترسی جدید، مدیر را دوباره معرفی کنید.</small>:<form method="post" action="/admin/api/partners/bank-operational-grant">
            <input type="hidden" name="partner" value={partner}/><input type="hidden" name="nominationId" value={manager.id}/>
            <input type="hidden" name="capability" value={item.capability}/><input type="hidden" name="operation" value={item.data?"revoke":"grant"}/>
            <label><input type="checkbox" name="confirm" value="true" required/> {item.data?"لغو":"فعال‌کردن"} این دسترسی را تأیید می‌کنم</label>
            <button type="submit">{item.data?"لغو مجوز":"فعال‌کردن دسترسی"}</button>
          </form>}
        </>}
      </div>)}
    </section>:null}
    </div></div>
    <section className="admin-users__create"><h2>کارکنان</h2>
      {staff ? <>
        {(account.scopedId === undefined || account.scopedStaff) ? nomineeForm("staff-nominate","معرفی کارمند") : null}
        <div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>کارمند</th><th>عنوان معرفی‌شده</th><th>عملیات</th></tr></thead>
          <tbody>{staff.items.map(row => <tr key={row.id}><td>{adminUserDigits(account.displayNames[row.userId]||"نام در دسترس نیست")}</td><td>{kind==="banks"?"کارمند بانک":"کارمند سازمان"}</td><td>{cancelForm("staff-cancel",row.id,"لغو معرفی")}</td></tr>)}
            {staff.items.length === 0 ? <tr><td colSpan={3}>هنوز موردی ثبت نشده است.</td></tr> : null}</tbody>
        </table></div>
        <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>
          {page > 1 ? <Link href={url + `&page=${page-1}`}>صفحه قبل</Link> : null}
          {staff.hasMore && page < 10000 ? <Link href={url + `&page=${page+1}`}>صفحه بعد</Link> : null}
        </footer>
      </> : <Unavailable />}
    </section>
  </section>;
}
