import Link from "next/link";
import { randomUUID } from "node:crypto";
import { PilotApiError } from "@/lib/pilotOperations";
import { isUuid } from "@/lib/adminPartnerPeople";
import { internalStaffWebEnabled, listInternalStaff, readDirectoryGrant, type InternalStaffPage, type InternalStaffAction, type DirectoryGrant } from "@/lib/adminInternalStaff";
import { AccountPicker, readAccountSelection } from "../../partners/AccountPicker";

type Query = Record<string, string | string[] | undefined>;
function first(value: Query[string]) { return Array.isArray(value) ? value[0] : value; }
const path = "/admin/users/internal-staff";

export default async function InternalStaffPageView({ searchParams }: { searchParams: Promise<Query> }) {
  if (!internalStaffWebEnabled()) return <section className="admin-users" dir="rtl"><h1>کارکنان داخلی چارخونه</h1><p role="alert">این قابلیت هنوز فعال نشده است.</p><Link href="/admin/users">بازگشت</Link></section>;
  const q = await searchParams;
  const parsed = Number(first(q.page) ?? "1");
  const page = Number.isSafeInteger(parsed) && parsed >= 1 && parsed <= 10000 ? parsed : 1;
  let staff: InternalStaffPage | undefined;
  try { staff = await listInternalStaff(page); } catch { /* No fixture fallback. */ }
  const account = staff ? await readAccountSelection(first(q.search), first(q.subject), first(q.accountPage)) : undefined;
  const grants = await Promise.all((staff?.items ?? []).map(async row => {
    try { return { id: row.id, grant: await readDirectoryGrant(row.id), unavailable: false }; }
    catch (error) { return { id: row.id, grant: undefined, unavailable: !(error instanceof PilotApiError && error.status === 404) }; }
  }));
  const retry = first(q.nominationId);
  const nominationId = isUuid(retry) ? retry : randomUUID();
  const hidden = (action: InternalStaffAction, id: string) => <><input type="hidden" name="action" value={action}/><input type="hidden" name="id" value={id}/></>;
  const actionForm = (action: "cancel" | "revoke", id: string, label: string) =>
    <form action="/admin/api/users/internal-staff" method="post">{hidden(action,id)}<button type="submit" className="admin-users__toggle">{label}</button></form>;
  const grantView = (grant: DirectoryGrant, id: string) => <>
    <p>مجوز ثبت‌شده: {grant.revokedAtUtc ? "لغوشده" : "لغو نشده"}</p>
    <p>بانک‌ها: {grant.canReadBanks ? "مجاز" : "غیرمجاز"} · سازمان‌ها: {grant.canReadOrganizations ? "مجاز" : "غیرمجاز"} · کارگزاری‌ها: {grant.canReadBrokerages ? "مجاز" : "غیرمجاز"}</p>
    {grant.revokedAtUtc ? <small>برای اعطای اختیار جدید، معرفی و تأیید جدید لازم است.</small> : <>
      {Number.isSafeInteger(grant.revision) && grant.revision >= 1 ? <form action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
        {hidden("change",id)}<input type="hidden" name="expectedRevision" value={grant.revision}/>
        <label><input type="checkbox" name="canReadBanks" value="true" defaultChecked={grant.canReadBanks}/> مشاهده بانک‌ها</label>
        <label><input type="checkbox" name="canReadOrganizations" value="true" defaultChecked={grant.canReadOrganizations}/> مشاهده سازمان‌ها</label>
        <label><input type="checkbox" name="canReadBrokerages" value="true" defaultChecked={grant.canReadBrokerages}/> مشاهده کارگزاری‌ها</label>
        <button type="submit">ذخیره تغییر اختیارات</button>
        <small>برای حذف همه اختیارات از گزینه لغو مجوزها استفاده کنید.</small>
      </form> : <p role="alert">نسخه مجوز در دسترس نیست؛ ویرایش غیرفعال است.</p>}
      {actionForm("revoke",id,"لغو مجوزها")}
    </>}
  </>;
  return <section className="admin-users" dir="rtl">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>کارکنان داخلی چارخونه</h1><p>معرفی کارکنان و تعیین مجوزهای مستقل مشاهده مجموعه‌ها</p></div><Link href="/admin/users">بازگشت به کاربران</Link></header>
    {first(q.result)==="saved"?<p className="admin-users__notice" role="status">درخواست توسط Backend تأیید شد.</p>:null}
    {first(q.result)==="error"?<p className="admin-users__notice admin-users__notice--error" role="alert">درخواست تأیید نشد. وضعیت ثبت را بررسی کنید.</p>:null}
    <p>معرفی کارمند به معنی فعال‌سازی حساب، نقش ادمین یا اختیار مالی نیست.</p>
    {staff && account ? <>
      <AccountPicker selection={account} target="internal" kind="internal" partner=""/>
      {account.userId?<section className="admin-users__create"><h2>معرفی کارمند داخلی</h2><form action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
        {hidden("nominate",nominationId)}<input type="hidden" name="userId" value={account.userId}/>
        <button type="submit">معرفی حساب انتخاب‌شده</button></form></section>:null}
      <section className="admin-users__create"><h2>کارکنان معرفی‌شده</h2>
      {staff.items.length===0?<p>فهرست خالی است.</p>:staff.items.map(row=>{
        const state=grants.find(g=>g.id===row.id);
        return <section className="internal-staff-record" key={row.id}><h3>شناسه داخلی کاربر</h3><p><bdi>{row.userId}</bdi></p>
          {actionForm("cancel",row.id,"لغو معرفی کارمند")}
          <h3>مجوزهای مشاهده مجموعه‌ها</h3>
          {state?.unavailable?<p role="alert">وضعیت مجوز در دسترس نیست.</p>:state?.grant?grantView(state.grant,row.id):<form action="/admin/api/users/internal-staff" method="post" className="admin-users__create-form">
            {hidden("grant",row.id)}
            <label><input type="checkbox" name="canReadBanks" value="true"/> مشاهده بانک‌ها</label>
            <label><input type="checkbox" name="canReadOrganizations" value="true"/> مشاهده سازمان‌ها</label>
            <label><input type="checkbox" name="canReadBrokerages" value="true"/> مشاهده کارگزاری‌ها</label>
            <button type="submit">ثبت صریح مجوز</button>
            <small>نبود رکورد یا غیرفعال بودن قابلیت ممکن است پاسخ یکسان داشته باشند. ثبت فقط با تأیید Backend انجام می‌شود.</small>
          </form>}
        </section>;
      })}
      <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>{page>1?<Link href={path+`?page=${page-1}`}>صفحه قبل</Link>:null}{staff.hasMore&&page<10000?<Link href={path+`?page=${page+1}`}>صفحه بعد</Link>:null}</footer></section>
    </>:<p role="alert">فهرست واقعی کارکنان در دسترس نیست؛ داده نمونه نمایش داده نمی‌شود.</p>}
  </section>;
}
