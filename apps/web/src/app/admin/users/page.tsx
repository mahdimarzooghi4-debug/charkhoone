import Link from "next/link";
import { directoryUserName } from "@/lib/adminDirectoryName";
import AccountProvisioning, { ProvisioningHistory } from "./AccountProvisioning";
import { adminUserDigits } from "@/lib/adminUserDisplay";
import { provisioningEnabled, provisioningLabels, isProvisioningCategory } from "@/lib/adminAccountProvisioning";
import { internalStaffWebEnabled } from "@/lib/adminInternalStaff";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { pilotApiRequest, PilotApiError, type PlatformUserListResponse } from "@/lib/pilotOperations";

type SearchParams = Promise<Record<string, string | string[] | undefined>>;

function firstValue(value: string | string[] | undefined) {
  return Array.isArray(value) ? value[0] : value;
}

function positiveInt(value: string | undefined, fallback: number) {
  const parsed = Number.parseInt(value ?? "", 10);
  return Number.isInteger(parsed) && parsed > 0 ? parsed : fallback;
}

function createdAt(timestamp: number | null) {
  if (!timestamp || !Number.isFinite(timestamp)) return "ثبت نشده";
  return adminUserDigits(new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "short",
    timeZone: "UTC",
  }).format(new Date(timestamp)));
}

function UserIdentity({user,staffRead}:{user:PlatformUserListResponse["items"][number];staffRead:boolean}) {
  const name=directoryUserName(user.firstName,user.lastName,staffRead?null:user.profileName);
  const known=name.text!=="ثبت نشده";
  const first=known?Array.from(name.text)[0]:null;
  return <div className="admin-user-identity"><span className="admin-user-avatar" aria-hidden="true">{first??<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7"><circle cx="12" cy="8" r="4"/><path d="M4 21v-2a8 8 0 0 1 16 0v2"/></svg>}</span>
    <div><strong>{known?adminUserDigits(name.text):"نام ثبت نشده"}</strong>
      <small><bdi>{adminUserDigits(user.username)}</bdi>{user.isCurrent?<span> · حساب شما</span>:null}</small>
      {user.email?<small><bdi>{adminUserDigits(user.email)}</bdi></small>:null}</div>
  </div>;
}

function UserLoadError({ error }: { error: unknown }) {
  const apiError = error instanceof PilotApiError ? error : null;
  const authError = apiError?.status === 401 || apiError?.status === 403;
  const unavailable = apiError?.status === 503;

  return (
    <section className="admin-users__state" role="alert">
      <strong>{authError ? "دسترسی مدیر تأیید نشد" : "فهرست کاربران در دسترس نیست"}</strong>
      <p>
        {authError
          ? "برای مشاهده فهرست، با حساب مدیر مجاز وارد شوید."
          : unavailable
            ? "فهرست کاربران در دسترس نیست."
            : "لطفاً دوباره تلاش کنید."}
      </p>
      {authError ? <Link href="/admin/login">ورود مجدد</Link> : null}
    </section>
  );
}

export default async function AdminUsersPage({ searchParams }: { searchParams: SearchParams }) {
  const access = await readAdminPanelAccess();
  if (access.mode === "denied" || (access.mode === "staff" && !access.operations.canReadUserDirectory))
    return <p role="alert">دسترسی تأیید نشد.</p>;
  const staffRead = access.mode === "staff";
  const staffManagementEnabled = internalStaffWebEnabled();
  const canRead = access.mode === "admin" || (access.mode === "staff" && access.operations.canReadUserDirectory);
  const query = await searchParams;
  const provision= !staffRead && provisioningEnabled();
  const workflowOpen=provision&&Boolean(firstValue(query.category)||firstValue(query.provisioningId)||firstValue(query.view)==="create");
  const historyOpen=provision&&!workflowOpen&&(firstValue(query.view)==="requests"||firstValue(query.requestPage)!==undefined);
  const followOpen=workflowOpen&&Boolean(firstValue(query.provisioningId));
  const directoryOpen=!workflowOpen&&!historyOpen;
  const search = (firstValue(query.search) ?? "").trim().slice(0, 120);
  const page = positiveInt(firstValue(query.page), 1);
  let response: PlatformUserListResponse | undefined;
  let error: unknown;

  try {
    if (canRead && directoryOpen) response = staffRead ? await pilotApiRequest<PlatformUserListResponse>(
      `/api/v1/internal-staff/operations/users?${new URLSearchParams({search, page: String(page), pageSize: "25"})}`) :
      await pilotApiRequest<PlatformUserListResponse>(`/api/v1/admin/users/directory?${new URLSearchParams({search, page: String(page), pageSize: "25"})}`);
  } catch (caught) {
    error = caught;
  }

  return (
    <section className="admin-users admin-users--central-directory" data-name="Admin / Users">
      <header className="admin-users__header admin-user-workspace-header">
        <div className="admin-users__heading">
          <div className="admin-product__breadcrumb">مدیریت چارخونه / کاربران</div>
          <h1>{followOpen?"پیگیری حساب":workflowOpen?"ایجاد حساب":"مدیریت کاربران"}</h1>
          <p>{followOpen?"وضعیت و اقدام بعدی حساب":workflowOpen?"نوع حساب و مشخصات صاحب حساب را وارد کنید.":"حساب‌های ثبت‌شده، وضعیت و دسترسی‌ها"}</p>
        </div>
        {workflowOpen?<Link href="/admin/users" className="admin-user-secondary">بازگشت به فهرست <span dir="ltr" aria-hidden="true">‹</span></Link>:provision?<Link href="/admin/users?category=internal-staff" className="admin-product__primary">ایجاد حساب <span aria-hidden="true">＋</span></Link>:null}
      </header>
      {!staffRead&&!workflowOpen?<nav className="admin-users__management-nav admin-user-workspace-tabs" aria-label="مدیریت کاربران">
        <Link href="/admin/users" aria-current={directoryOpen?"page":undefined}>فهرست کاربران</Link>
        {provision?<Link href="/admin/users?view=requests" aria-current={historyOpen?"page":undefined}>درخواست‌های راه‌اندازی</Link>:null}
        {staffManagementEnabled?<Link href="/admin/users/internal-staff">کارکنان و دسترسی‌ها</Link>:<small>مدیریت کارکنان هنوز فعال نیست.</small>}
      </nav>:null}
      {!staffRead && firstValue(query.result) === "updated" ? (
        <p className="admin-users__notice" role="status">عملیات ثبت شد. وضعیت حساب را در فهرست بررسی کنید.</p>
      ) : null}
      {!staffRead && firstValue(query.result) === "error" ? (
        <p className="admin-users__notice admin-users__notice--error" role="alert">
          عملیات انجام نشد. لطفاً دوباره تلاش کنید.
        </p>
      ) : null}

      {workflowOpen?<AccountProvisioning query={query}/>:null}
      {historyOpen?<ProvisioningHistory query={query}/>:null}
      {directoryOpen?<>

      <section className="admin-product__directory"><div className="admin-product__directory-heading"><h2 className="admin-users__section-title">فهرست کاربران</h2>{response&&!staffRead&&<a className="admin-user-secondary" href={"/admin/reports/admin-users"+(search?"?"+new URLSearchParams({search}).toString():"")}>خروجی اکسل</a>}{response?<p>{adminUserDigits(response.items.length.toLocaleString("fa-IR"))} حساب در این صفحه</p>:<p>حساب‌های ثبت‌شده و وضعیت دسترسی</p>}</div>
      {response&&!staffRead&&<p className="admin-users__report-note">خروجی شامل همه نتایج جست‌وجو تا سقف ۱۰۰ حساب است؛ در صورت بیشتر بودن، جست‌وجو را محدود کنید. خروجی ناقص یا شماره کامل ارسال نمی‌شود.</p>}
      {canRead ? <form className="admin-users__search-form" action="/admin/users" method="get">
        <label className="admin-user-visually-hidden" htmlFor="user-search">جست‌وجو در کاربران</label>
        <input id="user-search" name="search" defaultValue={search} maxLength={120} placeholder="جست‌وجو با نام، نام کاربری یا ایمیل" />
        <button type="submit">جست‌وجو</button>
        {search ? <Link href="/admin/users">حذف جست‌وجو</Link> : null}
      </form> : null}

      {error ? (
        <UserLoadError error={error} />
      ) : response ? (
        <>
          <div className="admin-users__table-wrap">
            <table className="admin-users__live-table">
              <thead>
                <tr>
                  <th>کاربر</th>
                  {!staffRead ? <th>نوع حساب</th> : null}
                  <th>وضعیت</th>
                  <th>تاریخ ایجاد</th>
                  <th>عملیات</th>
                </tr>
              </thead>
              <tbody>
                {response.items.map((user) => (
                  <tr key={user.id}>
                    <td><UserIdentity user={user} staffRead={staffRead}/></td>
                    {!staffRead ? <td>{isProvisioningCategory(user.provisioningCategory) ? provisioningLabels[user.provisioningCategory] : user.isCurrent || user.isPlatformAdmin===true ? "مدیر چارخونه" : user.isCustomer===true ? "مشتری" : "نقش تأیید نشده"}</td> : null}
                    <td>
                      <span className={`admin-users__status ${user.enabled ? "admin-users__status--active" : "admin-users__status--limited"}`}>
                        {user.enabled ? "فعال" : "غیرفعال"}
                      </span>
                    </td>
                    <td>{createdAt(user.createdTimestamp)}</td>
                    <td>
                      {staffRead ? <span>فقط مشاهده</span> : <div className="admin-users__row-actions admin-user-actions">
                        {user.provisioningId && provisioningEnabled() ? <Link href={`/admin/users?provisioningId=${encodeURIComponent(user.provisioningId)}`} className="admin-user-secondary">پیگیری حساب <span dir="ltr" aria-hidden="true">‹</span></Link> : null}
                        {user.enabledAction === "onboarding" ? <small>ابتدا مراحل تعریف حساب را تکمیل کنید</small> : null}
                        {user.isCurrent ? <small>حساب شما</small> : null}
                        {user.enabledAction === "enable" || user.enabledAction === "disable" ? <details className="admin-users__action-confirm"><summary className={`admin-user-secondary ${user.enabledAction==="disable"?"admin-user-danger":""}`}>{user.provisioningId?(user.enabledAction === "disable" ? "غیرفعال‌کردن" : "فعال‌کردن"):"مدیریت حساب"} <span dir="ltr" aria-hidden="true">‹</span></summary><form action={`/admin/api/users/${encodeURIComponent(user.id)}/enabled`} method="post">
                        <input type="hidden" name="enabled" value={user.enabledAction === "enable" ? "true" : "false"} />
                        <button className={`admin-users__toggle ${user.enabledAction==="disable"?"admin-user-danger":""}`} type="submit">
                          {user.enabledAction === "disable" ? "تأیید غیرفعال‌سازی" : "تأیید فعال‌سازی"}
                        </button>
                      </form></details> : null}
                      </div>}
                    </td>
                  </tr>
                ))}
                {response.items.length === 0 ? (
                  <tr><td colSpan={staffRead ? 4 : 5} className="admin-users__empty-cell">کاربری با این مشخصات پیدا نشد.</td></tr>
                ) : null}
              </tbody>
            </table>
          </div>
          <footer className="admin-users__live-footer">
            <span>صفحهٔ {adminUserDigits(response.page.toLocaleString("fa-IR"))}</span>
            {page > 1 ? <Link href={`/admin/users?${new URLSearchParams({ page: String(page - 1), ...(search ? { search } : {}) }).toString()}`}>صفحهٔ قبل</Link> : null}
            {response.hasMore ? (
              <Link href={`/admin/users?${new URLSearchParams({ page: String(page + 1), ...(search ? { search } : {}) }).toString()}`}>
                صفحهٔ بعد
              </Link>
            ) : null}
          </footer>
        </>
      ) : null}
      </section>
      </>:null}
    </section>
  );
}
