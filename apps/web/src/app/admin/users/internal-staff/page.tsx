import Link from "next/link";
import { selfIdentityActivationEnabled } from "@/lib/adminSelfIdentity";
import { randomUUID } from "node:crypto";
import { PilotApiError } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import { internalStaffWebEnabled, listInternalStaff, readDirectoryGrant, type InternalStaffPage, type InternalStaffAction, type DirectoryGrant, operationWebEnabled, operationKeys, readOperationGrants,paymentDetailPermissionWebEnabled } from "@/lib/adminInternalStaff";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { AccountPicker, readAccountSelection } from "../../partners/AccountPicker";

type Query = Record<string, string | string[] | undefined>;
function first(value: Query[string]) { return Array.isArray(value) ? value[0] : value; }
const path = "/admin/users/internal-staff";

export default async function InternalStaffPageView({ searchParams }: { searchParams: Promise<Query> }) {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const q = await searchParams;
  const bootstrap = selfIdentityActivationEnabled(process.env) ? <section className="admin-users__create"><h2>اتصال هویت حساب مدیر فعلی</h2><p>فقط هویت حسابی که اکنون با آن وارد شده‌اید ثبت می‌شود. هیچ نقش یا اختیار جدیدی اعطا نمی‌شود.</p>{first(q.identityResult)==="saved" ? <p role="status">ثبت هویت تأیید شد.</p> : first(q.identityResult)==="error" ? <p role="alert">ثبت هویت تأیید نشد؛ وضعیت سرویس را بررسی کنید.</p> : null}<form action="/admin/api/users/self-identity" method="post"><button type="submit" name="confirm" value="self" className="admin-users__toggle">تأیید حساب</button></form></section> : null;
  if (!internalStaffWebEnabled()) return <section className="admin-users admin-users--staff-management" dir="rtl"><header className="admin-users__header"><div className="admin-users__heading"><h1>کارکنان داخلی چارخونه</h1><p>معرفی کارکنان و مدیریت اختیارات</p></div></header><nav className="admin-users__management-nav" aria-label="مدیریت کاربران و کارکنان"><Link href="/admin/users">حساب‌های کاربران</Link><Link href={path} aria-current="page">کارکنان و دسترسی‌ها</Link></nav><section className="admin-users__state" role="status"><strong>مدیریت کارکنان هنوز فعال نیست.</strong><p>پس از فعال‌سازی، می‌توانید کارکنان و اختیارات آن‌ها را مدیریت کنید.</p></section>{bootstrap}</section>;
  const parsed = Number(first(q.page) ?? "1");
  const page = Number.isSafeInteger(parsed) && parsed >= 1 && parsed <= 10000 ? parsed : 1;
  let staff: InternalStaffPage | undefined;
  let loadStatus: number | undefined;
  try { staff = await listInternalStaff(page); } catch (error) { loadStatus = error instanceof PilotApiError ? error.status : undefined; }
  const scopedId = first(q.provisioningId);
  const account = staff ? await readAccountSelection(first(q.search), first(q.subject), first(q.accountPage),
    scopedId !== undefined ? {id:scopedId,kind:"internal",partner:""} : undefined) : undefined;
  const grants = await Promise.all((staff?.items ?? []).map(async row => {
    try { return { id: row.id, grant: await readDirectoryGrant(row.id), unavailable: false }; }
    catch (error) { return { id: row.id, grant: undefined, unavailable: !(error instanceof PilotApiError && error.status === 404) }; }
  }));
  const operationsEnabled = operationWebEnabled();
  const operationRows = operationsEnabled ? await Promise.all((staff?.items ?? []).map(async row => {
    try { return { id: row.id, items: await readOperationGrants(row.id) }; }
    catch { return { id: row.id, items: undefined }; }
  })) : [];
  const retry = first(q.nominationId);
  const nominationId = isUuid(retry) ? retry : randomUUID();
  const hidden = (action: InternalStaffAction, id: string) => <><input type="hidden" name="action" value={action}/><input type="hidden" name="id" value={id}/></>;
  const actionForm = (action: "cancel" | "revoke", id: string, label: string) =>
    <form action="/admin/api/users/internal-staff" method="post">{hidden(action,id)}<button type="submit" className="admin-users__toggle">{label}</button></form>;
  const grantView = (grant: DirectoryGrant, id: string) => <>
    <p>مجوز ثبت‌شده: {grant.revokedAtUtc ? "لغوشده" : "لغو نشده"}</p>
    <p>بانک‌ها: {grant.canReadBanks ? "مجاز" : "غیرمجاز"} · سازمان‌ها: {grant.canReadOrganizations ? "مجاز" : "غیرمجاز"} · کارگزاری‌ها: {grant.canReadBrokerages ? "مجاز" : "غیرمجاز"}</p>
    {grant.revokedAtUtc ? <small>برای فعال‌کردن دسترسی جدید، معرفی و تأیید جدید لازم است.</small> : <>
      {Number.isSafeInteger(grant.revision) && grant.revision >= 1 ? <form action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
        {hidden("change",id)}<input type="hidden" name="expectedRevision" value={grant.revision}/>
        <label><input type="checkbox" name="canReadBanks" value="true" defaultChecked={grant.canReadBanks}/> مشاهده بانک‌ها</label>
        <label><input type="checkbox" name="canReadOrganizations" value="true" defaultChecked={grant.canReadOrganizations}/> مشاهده سازمان‌ها</label>
        <label><input type="checkbox" name="canReadBrokerages" value="true" defaultChecked={grant.canReadBrokerages}/> مشاهده کارگزاری‌ها</label>
        <button type="submit">ذخیره تغییر اختیارات</button>
        <small>برای حذف همه اختیارات از گزینه لغو مجوزها استفاده کنید.</small>
      </form> : <p role="alert">اطلاعات مجوز در دسترس نیست؛ ویرایش ممکن نیست.</p>}
      {actionForm("revoke",id,"لغو مجوزها")}
    </>}
  </>;
  return <section className="admin-users admin-users--staff-management" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>کارکنان داخلی چارخونه</h1><p>معرفی کارکنان و تعیین مجوزهای مستقل مشاهده مجموعه‌ها</p></div></header>
    <nav className="admin-users__management-nav" aria-label="مدیریت کاربران و کارکنان"><Link href="/admin/users">حساب‌های کاربران</Link><Link href={path} aria-current="page">کارکنان و دسترسی‌ها</Link></nav>
    {first(q.result)==="saved"?<p className="admin-users__notice" role="status">درخواست تأیید شد.</p>:null}
    {first(q.result)==="error"?<p className="admin-users__notice admin-users__notice--error" role="alert">درخواست تأیید نشد. وضعیت ثبت را بررسی کنید.</p>:null}
    <p>معرفی کارمند به معنی فعال‌سازی حساب، نقش ادمین یا اختیار مالی نیست.</p>
    {loadStatus === 403 ? bootstrap : null}
    {staff && account ? <>
      <AccountPicker selection={account} target="internal" kind="internal" partner=""/>
      {account.userId?<section className="admin-users__create"><h2>معرفی کارمند داخلی</h2><form action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
        {hidden("nominate",nominationId)}<input type="hidden" name="userId" value={account.userId}/>
        <button type="submit">معرفی حساب انتخاب‌شده</button></form></section>:null}
      <section className="admin-users__create"><h2>کارکنان</h2>
      {staff.items.length===0?<p>هنوز موردی ثبت نشده است.</p>:staff.items.map(row=>{
        const state=grants.find(g=>g.id===row.id);
        return <section className="internal-staff-record" key={row.id}><h3>{typeof row.displayName==="string"&&/^\p{L}[\p{L}\p{M} .‌'-]{0,119}$/u.test(row.displayName)?row.displayName:"نام ثبت نشده"}</h3><p>کارمند چارخونه</p>
          {actionForm("cancel",row.id,"لغو معرفی کارمند")}
          <h3>مجوزهای مشاهده مجموعه‌ها</h3>
          {state?.unavailable?<p role="alert">وضعیت دسترسی در دسترس نیست.</p>:state?.grant?grantView(state.grant,row.id):<form action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
            {hidden("grant",row.id)}
            <label><input type="checkbox" name="canReadBanks" value="true"/> مشاهده بانک‌ها</label>
            <label><input type="checkbox" name="canReadOrganizations" value="true"/> مشاهده سازمان‌ها</label>
            <label><input type="checkbox" name="canReadBrokerages" value="true"/> مشاهده کارگزاری‌ها</label>
            <button type="submit">ذخیره دسترسی‌ها</button>

          </form>}
          {operationsEnabled ? <section>
            <h3>دسترسی‌ها</h3>
            {operationRows.find(entry => entry.id === row.id)?.items === undefined ? <p role="alert">وضعیت دسترسی‌ها در دسترس نیست.</p> :
              operationKeys.filter(key=>key!=="payments.detail.read"||paymentDetailPermissionWebEnabled()).map(key => {
                const current = operationRows.find(entry => entry.id === row.id)?.items?.find(item => item.capability === key);
                const allowed = current?.allowed ?? false;
                if (key === "users.account.create" && !allowed) return <p key={key}>ایجاد حساب عمومی: غیرفعال</p>;
                return <form key={key} action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
                  <input type="hidden" name="action" value="operation"/><input type="hidden" name="id" value={row.id}/>
                  <input type="hidden" name="capability" value={key}/><input type="hidden" name="expectedRevision" value={current?.revision ?? 0}/>
                  <input type="hidden" name="allowed" value={String(!allowed)}/>
                  <p>{key === "cases.queue.read" ? "مشاهده صف پرونده‌ها" : key === "payments.queue.read" ? "مشاهده صف پرداخت‌ها"  : key === "users.directory.read" ? "مشاهده و جست‌وجوی کاربران" : key === "users.account.create" ? "مجوز قدیمی ایجاد حساب عمومی (غیرفعال در اجرا)" : key==="payments.detail.read"?"مشاهده جزئیات پرداخت":"مشاهده جزئیات پرونده"}: {allowed ? "اعطاشده" : "اعطا نشده"}</p>
                  <button type="submit">{allowed ? "لغو دسترسی" : "فعال‌کردن دسترسی"}</button>
                </form>;
              })}
            <small>مجوز مشاهده به معنای اختیار تغییر پرونده یا پرداخت نیست.</small>
          </section> : null}
        </section>;
      })}
      <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>{page>1?<Link href={path+`?page=${page-1}`}>صفحه قبل</Link>:null}{staff.hasMore&&page<10000?<Link href={path+`?page=${page+1}`}>صفحه بعد</Link>:null}</footer></section>
    </>:<section className="admin-users__state" role="alert"><strong>{loadStatus === 403 ? "دسترسی مدیریت کارکنان تأیید نشد" : loadStatus === 404 ? "مدیریت کارکنان فعال نیست" : "فهرست کارکنان در دسترس نیست"}</strong><p>{loadStatus === 403 ? "برای مدیریت کارکنان، ابتدا هویت حساب مدیر را ثبت کنید." : "لطفاً بعداً دوباره تلاش کنید."}</p></section>}
  </section>;
}
