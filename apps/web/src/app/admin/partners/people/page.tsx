import { manualReviewUiReady } from "@/lib/bankManualReview";
import { bankPlanGrantWebEnabled, readBankPlanGrant } from "@/lib/adminBankPlanAuthoring";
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
import { bankAdminGrant,bankGrantWebEnabled,organizationAdminGrant,organizationGrantWebEnabled,currentManager, isPeopleKind, isUuid, peopleWebEnabled, staffDelegation, staffNominations, type Delegation, type Nomination, type NominationPage, type PeopleAction } from "@/lib/adminPartnerPeople";

type Query = Record<string, string | string[] | undefined>;
function first(value: Query[string]) { return Array.isArray(value) ? value[0] : value; }
function missing(error: unknown) { return error instanceof PilotApiError && error.status === 404; }
function Unavailable() { return <p role="alert">اطلاعات در دسترس نیست یا این قابلیت هنوز فعال نشده است.</p>; }

export default async function PeoplePage({ searchParams }: { searchParams: Promise<Query> }) {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const q = await searchParams;
  const kind = first(q.kind), partner = first(q.partner);
  if (!peopleWebEnabled() || !isPeopleKind(kind) || !isUuid(partner))
    return <section className="admin-users admin-users--staff-management" dir="rtl"><h1>مدیریت مدیران و کارکنان</h1><Unavailable /><Link href="/admin/partners">بازگشت</Link></section>;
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
    {capability:"manual-review",title:"بررسی و تصمیم‌گیری دستی درخواست‌ها",description:"بررسی درخواست‌های مجاز همین بانک؛ مستقل از مشاهده و مستند پرداخت."},
    {capability:"funding-evidence",title:"ثبت مستند پرداخت بانکی",description:"ثبت رسید و مرجع پرداخت خارج از پنل؛ بدون اجرای پرداخت یا تغییر مانده مالی."},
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
  const scopedId = first(q.provisioningId);
  const account = await readAccountSelection(first(q.search), first(q.subject), first(q.accountPage),
    scopedId !== undefined ? {id:scopedId,kind,partner} : undefined);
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
      <button type="submit" disabled={!account.userId}>{label}</button>
    </form>;
  const cancelForm = (action: "manager-cancel" | "staff-cancel" | "revoke", id: string, label: string) =>
    <form action="/admin/api/partners/people" method="post">{hidden(action,id)}<button className="admin-users__toggle" type="submit">{label}</button></form>;

  const bankGrantForm=(action:BankAdminGrantAction,id:string,label:string,disabled:boolean=false)=>
    <form action="/admin/api/partners/people" method="post" className="admin-users__create-form">
      {hidden(action,id)}
      <label><input type="checkbox" name="confirm" value="true" required disabled={disabled}/> تأیید صریح این تغییر</label>
      <button type="submit" disabled={disabled}>{label}</button>
    </form>;
  const bankGrantPanel=(capability:BankAdminCapability,data:BankAdminGrant|undefined,failed:boolean,title:string)=>{
    const prefix=capability==="summary"?"bank-summary":"bank-requests";
    const grantAction=(prefix+"-grant") as BankAdminGrantAction,revokeAction=(prefix+"-revoke") as BankAdminGrantAction;
    return <div><h3>{title}</h3>
      {failed?<Unavailable/>:data?<><p>وضعیت: {data.revokedAtUtc?"لغوشده":"مجاز"}</p>
        {!data.revokedAtUtc&&manager?bankGrantForm(revokeAction,manager.id,"لغو مجوز"): <small>برای اختیار جدید، معرفی و تأیید جدید لازم است.</small>}</>
      :manager?<><p>مجوز ثبت نشده یا قابلیت فعال نیست.</p>
        {bankGrantForm(grantAction,manager.id,"ثبت مجوز مشاهده",capability==="request-references"&&(!bankSummary||!!bankSummary.revokedAtUtc))}</>:null}
    </div>;
  };

  return <section className="admin-users admin-users--staff-management" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>مدیران و کارکنان {kind === "banks" ? "بانک" : "سازمان"}</h1>
      <p>{selectedPartner?.name ?? "مجموعه انتخاب‌شده"} · کد همکاری: <bdi>{adminUserDigits(formatPartnerCode(selectedPartner?.partnerCode,kind))}</bdi></p></div><Link href={`/admin/partners?kind=${kind}`}>بازگشت به همکاران</Link></header>
    <p>معرفی اشخاص به معنای فعال‌سازی حساب یا اعطای مجوز مالی نیست. ابتدا حساب واقعی کاربر را انتخاب کنید.</p>
    <AccountPicker selection={account} target="people" kind={kind} partner={partner} />
    {first(q.result) === "saved" ? <p role="status" className="admin-users__notice">عملیات توسط سرویس تأیید شد.</p> : null}
    {first(q.result) === "error" ? <p role="alert" className="admin-users__notice admin-users__notice--error">عملیات تأیید نشد. لطفاً وضعیت را بررسی کنید.</p> : null}
    <section className="admin-users__create"><h2>مدیر معرفی‌شده</h2>
      {managerError ? <Unavailable /> : manager ? <>
        <p>{account.userId===manager.userId && account.selected ? adminUserDigits([account.selected.firstName,account.selected.lastName].filter(Boolean).join(" ") || account.selected.username) : "نام مدیر در این پاسخ در دسترس نیست"}</p><small>سمت: مدیر مجموعه</small>
        {cancelForm("manager-cancel", manager.id, "لغو معرفی مدیر")}
        <h3>اختیار مدیریت معرفی کارکنان</h3>
        {grantError ? <Unavailable /> : grant ? <>
          <p>وضعیت مجوز: {grant.revokedAtUtc ? "لغوشده" : "ثبت‌شده"}</p>
          <p>مشاهده: {grant.canList ? "مجاز" : "غیرمجاز"} · معرفی: {grant.canNominate ? "مجاز" : "غیرمجاز"} · لغو معرفی: {grant.canCancel ? "مجاز" : "غیرمجاز"}</p>
          {!grant.revokedAtUtc ? cancelForm("revoke", manager.id, "لغو اختیار") : <small>برای اختیار جدید، معرفی و تأیید جدید لازم است.</small>}
        </> : <form action="/admin/api/partners/people" method="post" className="admin-users__create-form">
          {hidden("grant",manager.id)}
          <label><input type="checkbox" name="canList" value="true" /> مشاهده فهرست</label>
          <label><input type="checkbox" name="canNominate" value="true" /> معرفی کارکنان</label>
          <label><input type="checkbox" name="canCancel" value="true" /> لغو معرفی کارکنان</label>
          <button type="submit">ثبت صریح اختیار</button>
          <small>ثبت اختیار توسط سامانه تأیید می‌شود.</small>
        </form>}
      </> : <><p>مدیر معرفی‌شده قابل مشاهده نیست؛ ممکن است رکوردی وجود نداشته باشد یا قابلیت غیرفعال باشد.</p>{nomineeForm("manager-nominate","معرفی مدیر")}</>}
    </section>
    {orgGrantVisible&&manager?<section className="admin-users__create"><h2>مجوز مشاهده پنل سازمان</h2><p>مختص همین سازمان و مدیر فعلی؛ هیچ اختیار پرداخت یا معرفی مالی ایجاد نمی‌کند.</p>{orgGrantError?<p role="alert">وضعیت مجوز در دسترس نیست.</p>:orgGrant?.revokedAtUtc?<p>مجوز لغو شده است.</p>:<form method="post" action="/admin/api/partners/people">{hidden(orgGrant?"organization-read-revoke":"organization-read-grant",manager.id)}<label><input type="checkbox" name="confirm" value="true" required/> تأیید تغییر مجوز</label><button className="admin-users__toggle" type="submit">{orgGrant?"لغو مشاهده پنل سازمان":"اعطای مشاهده پنل سازمان"}</button></form>}</section>:null}
    {bankGrantVisible&&manager?<section className="admin-users__create">
      <h2>دسترسی عملیاتی بانک</h2>
      <p>این مجوزها مستقل از مدیریت کارکنان‌اند و فقط برای بانک انتخاب‌شده هستند. هیچ اختیار تأیید وام، پرداخت یا تسویه ایجاد نمی‌کنند.</p>
      {bankGrantPanel("summary",bankSummary,bankSummaryError,"مشاهده طرح‌ها و خلاصه درخواست‌ها")}
      {bankGrantPanel("request-references",bankRequests,bankRequestsError,"مشاهده فهرست درخواست‌های ارسال‌شده به بانک")}
      <p>فهرست درخواست‌ها فقط شناسه، طرح، تاریخ و وضعیت ثبت‌شده را نشان می‌دهد. اطلاعات هویتی و مبلغ تأییدنشده نمایش داده نمی‌شود.</p>
    </section>:null}
    {planGrantLink&&<section className="admin-users__create admin-product__operational-grants"><h2>مدیریت طرح‌های بانک</h2><p>اختیار مستقل ایجاد و انتشار طرح‌های عمومی، فقط برای مدیر فعلی این بانک.</p><Link className="admin-users__toggle" href={planGrantLink}>مدیریت اختیار طرح‌ها ←</Link></section>}
    {kind==="banks"&&manager&&bankOperationalGrantEnabled("manual-review")&&!manualReviewUiReady()&&<section className="admin-users__create"><h2>بررسی دستی درخواست‌ها</h2><p>تا زمان تکمیل مرجع معتبر و قابل تطبیق پرونده، ثبت تصمیم بانک در پنل در دسترس نیست.</p></section>}
    {manager && operationalGrants.length ? <section className="admin-users__create admin-product__operational-grants">
      <h2>مجوزهای مستقل عملیاتی بانک</h2>
      <p>هر مجوز فقط برای بانک و مدیر معرفی‌شده فعلی ثبت می‌شود. هیچ مجوز دیگری به‌صورت خودکار فعال نمی‌شود.</p>
      {operationalGrants.map(item=><div className="admin-product__grant-row" key={item.capability}>
        <div><h3>{item.title}</h3><p>{item.description}</p></div>
        {item.failed ? <Unavailable/> : <>
          <span className={"admin-users__status "+(item.data&&!item.data.revokedAtUtc?"admin-users__status--active":"admin-users__status--limited")}>{item.data?.revokedAtUtc?"لغوشده":item.data?"مجاز":"مجوز ثبت نشده"}</span>
          {item.data?.revokedAtUtc?<small>برای اختیار جدید، معرفی و تأیید جدید لازم است.</small>:<form method="post" action="/admin/api/partners/bank-operational-grant">
            <input type="hidden" name="partner" value={partner}/><input type="hidden" name="nominationId" value={manager.id}/>
            <input type="hidden" name="capability" value={item.capability}/><input type="hidden" name="operation" value={item.data?"revoke":"grant"}/>
            <label><input type="checkbox" name="confirm" value="true" required/> تأیید صریح {item.data?"لغو":"اعطای"} همین مجوز</label>
            <button type="submit">{item.data?"لغو مجوز":"اعطای مجوز"}</button>
          </form>}
        </>}
      </div>)}
    </section>:null}
    <section className="admin-users__create"><h2>کارکنان معرفی‌شده</h2>
      {staff ? <>
        {account.scopedId === undefined ? nomineeForm("staff-nominate","معرفی کارمند") : null}
        <div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>کارمند معرفی‌شده</th><th>عملیات</th></tr></thead>
          <tbody>{staff.items.map(row => <tr key={row.id}><td>{account.userId===row.userId && account.selected ? adminUserDigits([account.selected.firstName,account.selected.lastName].filter(Boolean).join(" ") || account.selected.username) : "نام کارمند در این پاسخ در دسترس نیست"}</td><td>{cancelForm("staff-cancel",row.id,"لغو معرفی")}</td></tr>)}
            {staff.items.length === 0 ? <tr><td colSpan={2}>فهرست خالی است.</td></tr> : null}</tbody>
        </table></div>
        <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>
          {page > 1 ? <Link href={url + `&page=${page-1}`}>صفحه قبل</Link> : null}
          {staff.hasMore && page < 10000 ? <Link href={url + `&page=${page+1}`}>صفحه بعد</Link> : null}
        </footer>
      </> : <Unavailable />}
    </section>
  </section>;
}
