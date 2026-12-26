import Link from "next/link";
import { directoryUserName } from "@/lib/adminDirectoryName";
import AccountProvisioning from "./AccountProvisioning";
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

function FullName({ firstName, lastName, profileName }: { firstName: string | null; lastName: string | null; profileName?: string | null }) {
  const name = directoryUserName(firstName, lastName, profileName);
  return <>{adminUserDigits(name.text)}</>;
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
            ? "سرویس مدیریت حساب‌های هویتی در حال حاضر در دسترس نیست."
            : "ارتباط امن پنل با سرویس هویت چارخونه برقرار نشد."}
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
  const search = (firstValue(query.search) ?? "").trim().slice(0, 120);
  const page = positiveInt(firstValue(query.page), 1);
  let response: PlatformUserListResponse | undefined;
  let error: unknown;

  try {
    if (canRead) response = staffRead ? await pilotApiRequest<PlatformUserListResponse>(
      `/api/v1/internal-staff/operations/users?${new URLSearchParams({search, page: String(page), pageSize: "25"})}`) :
      await pilotApiRequest<PlatformUserListResponse>(`/api/v1/admin/users/directory?${new URLSearchParams({search, page: String(page), pageSize: "25"})}`);
  } catch (caught) {
    error = caught;
  }

  const workflowOpen = Boolean(firstValue(query.category) || firstValue(query.provisioningId));
  const accountWorkflow = !staffRead ? <div id="define-account" className="admin-product__account-workflow">{!staffRead ? <section className="admin-users__create admin-users__protocol" aria-labelledby="create-user-heading">
        <h2 id="create-user-heading">تعریف حساب و انتصاب</h2>
        <p>مالک و مستأجر با شماره موبایل و کد تأیید خود ثبت‌نام می‌کنند. از این پنل فقط حساب کارکنان داخلی و مدیران بانک‌ها، سازمان‌ها و کارگزاری‌های ثبت‌شده تعریف می‌شود.</p>
        <p>مدیران پس از احراز هویت اولیه با نام کاربری و رمز عبور شخصی وارد می‌شوند، نه کد پیامکی. مدیر سامانه رمز یا کد پیامکی شخص را تعیین، دریافت یا مشاهده نمی‌کند.</p>
        <div className="admin-users__protocol-links">
          <Link href="/admin/users/internal-staff">انتصاب و اختیارات کارمند موجود</Link>
          <Link href="/admin/partners?kind=banks">مدیریت بانک‌ها</Link>
          <Link href="/admin/partners?kind=organizations">مدیریت سازمان‌ها</Link>
          <Link href="/admin/partners?kind=brokerages">مدیریت کارگزاری‌ها</Link>
        </div>
      </section> : null}
      {!staffRead && (provisioningEnabled() ? <AccountProvisioning query={query}/> : <section className="admin-users__state"><strong>تعریف حساب جدید</strong><p>این قابلیت هنوز فعال نیست.</p></section>)}</div> : null;

  return (
    <section className="admin-users admin-users--central-directory" data-name="Admin / Users">
      <header className="admin-users__header">
        <div className="admin-users__heading">
          <div className="admin-product__breadcrumb">مدیریت چارخونه <i aria-hidden="true">‹</i> کاربران</div><h1>مدیریت کاربران</h1>
          <p>مدیریت حساب‌ها، کارکنان و مدیران</p>
        </div>{!staffRead && provisioningEnabled() ? <a href="#define-account" className="admin-product__primary">تعریف حساب جدید <span aria-hidden="true">＋</span></a> : null}
      </header>
      {!staffRead ? <nav className="admin-users__management-nav" aria-label="مدیریت کاربران و کارکنان">
        <Link href="/admin/users" aria-current="page">حساب‌های کاربران</Link>
        <Link href="/admin/users/internal-staff">کارکنان داخلی و اختیارات</Link>
        {!staffManagementEnabled ? <small>مدیریت کارکنان هنوز فعال نیست.</small> : null}
      </nav> : null}

      {!staffRead && firstValue(query.result) === "updated" ? (
        <p className="admin-users__notice" role="status">عملیات ثبت شد. وضعیت حساب را در فهرست بررسی کنید.</p>
      ) : null}
      {!staffRead && firstValue(query.result) === "error" ? (
        <p className="admin-users__notice admin-users__notice--error" role="alert">
          عملیات انجام نشد. لطفاً دوباره تلاش کنید.
        </p>
      ) : null}

      {workflowOpen ? accountWorkflow : null}

      <section className="admin-product__directory"><div className="admin-product__directory-heading"><h2 className="admin-users__section-title">فهرست کاربران</h2><p>حساب‌های ثبت‌شده و وضعیت دسترسی</p></div>
      {canRead ? <form className="admin-users__search-form" action="/admin/users" method="get">
        <label htmlFor="user-search">جست‌وجو در کاربران</label>
        <input id="user-search" name="search" defaultValue={search} maxLength={120} placeholder="نام کاربری، نام هویتی یا ایمیل" />
        <button type="submit">جست‌وجو</button>
        {search ? <Link href="/admin/users">حذف جست‌وجو</Link> : null}
      </form> : null}

      {error ? (
        <UserLoadError error={error} />
      ) : response ? (
        <>
          <div className="admin-users__live-count">{adminUserDigits(response.items.length.toLocaleString("fa-IR"))} حساب در این صفحه</div>
          <div className="admin-users__table-wrap">
            <table className="admin-users__live-table">
              <thead>
                <tr>
                  <th>نام کاربری</th>
                  <th>نام و نام خانوادگی</th>
                  <th>ایمیل</th>
                  {!staffRead ? <th>نوع تعریف حساب</th> : null}
                  <th>وضعیت حساب</th>
                  <th>تاریخ ایجاد</th>
                  <th>عملیات</th>
                </tr>
              </thead>
              <tbody>
                {response.items.map((user) => (
                  <tr key={user.id}>
                    <td>
                      <strong>{adminUserDigits(user.username)}</strong>
                      {user.isCurrent ? <small>حساب فعلی شما</small> : null}
                    </td>
                    <td><FullName firstName={user.firstName} lastName={user.lastName} profileName={staffRead ? null : user.profileName} /></td>
                    <td><bdi>{adminUserDigits(user.email || "ثبت نشده")}</bdi></td>
                    {!staffRead ? <td>{isProvisioningCategory(user.provisioningCategory) ? provisioningLabels[user.provisioningCategory] : "نامشخص"}</td> : null}
                    <td>
                      <span className={`admin-users__status ${user.enabled ? "admin-users__status--active" : "admin-users__status--limited"}`}>
                        {user.enabled ? "فعال" : "غیرفعال"}
                      </span>
                    </td>
                    <td>{createdAt(user.createdTimestamp)}</td>
                    <td>
                      {staffRead ? <span>فقط مشاهده</span> : <div className="admin-users__row-actions">
                        {user.provisioningId && provisioningEnabled() ? <Link href={`/admin/users?provisioningId=${encodeURIComponent(user.provisioningId)}`}>پیگیری تعریف حساب</Link> : null}
                        {user.enabledAction === "onboarding" ? <small>ابتدا مراحل تعریف حساب را تکمیل کنید</small> : null}
                        {user.isCurrent ? <small>حساب جاری قابل غیرفعال‌سازی نیست</small> : null}
                        {user.enabledAction === "enable" || user.enabledAction === "disable" ? <details className="admin-users__action-confirm"><summary>{user.enabledAction === "disable" ? "غیرفعال‌کردن" : "فعال‌کردن"}</summary><form action={`/admin/api/users/${encodeURIComponent(user.id)}/enabled`} method="post">
                        <input type="hidden" name="enabled" value={user.enabledAction === "enable" ? "true" : "false"} />
                        <button className="admin-users__toggle" type="submit">
                          {user.enabledAction === "disable" ? "تأیید غیرفعال‌سازی" : "تأیید فعال‌سازی"}
                        </button>
                      </form></details> : null}
                      </div>}
                    </td>
                  </tr>
                ))}
                {response.items.length === 0 ? (
                  <tr><td colSpan={staffRead ? 6 : 7} className="admin-users__empty-cell">کاربری با این مشخصات پیدا نشد.</td></tr>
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
      {!workflowOpen ? accountWorkflow : null}
    </section>
  );
}
