import Link from "next/link";
import AccountProvisioning from "./AccountProvisioning";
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
  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "short",
    timeZone: "UTC",
  }).format(new Date(timestamp));
}

function FullName({ firstName, lastName }: { firstName: string | null; lastName: string | null }) {
  return <>{[firstName, lastName].filter(Boolean).join(" ") || "ثبت نشده"}</>;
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
          ? "ورود باید از مسیر OIDC انجام شود و حساب شما باید نقش platform-admin داشته باشد."
          : unavailable
            ? "سرویس مدیریت حساب‌های هویتی در حال حاضر در دسترس نیست."
            : "ارتباط امن پنل با سرویس هویت چارخونه برقرار نشد."}
      </p>
      {authError ? <Link href="/admin/login">ورود از مسیر OIDC</Link> : null}
      {apiError ? <small>کد: {apiError.code} · HTTP {apiError.status}</small> : null}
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

  return (
    <section className="admin-users admin-users--central-directory" data-name="Admin / Users">
      <header className="admin-users__header">
        <div className="admin-users__heading">
          <h1>مدیریت کاربران</h1>
          <p>مدیریت حساب‌های هویتی، تعریف کارکنان و مدیران مجاز</p>
        </div>
      </header>
      {!staffRead ? <nav className="admin-users__management-nav" aria-label="مدیریت کاربران و کارکنان">
        <Link href="/admin/users" aria-current="page">حساب‌های کاربران</Link>
        <Link href="/admin/users/internal-staff">کارکنان داخلی و اختیارات</Link>
        {!staffManagementEnabled ? <small>مدیریت کارکنان هنوز در محیط اجرا فعال نشده است.</small> : null}
      </nav> : null}

      {!staffRead && firstValue(query.result) === "updated" ? (
        <p className="admin-users__notice" role="status">نتیجه ثبت عملیات دریافت شد؛ وضعیت فعلی حساب را در فهرست بررسی کنید.</p>
      ) : null}
      {!staffRead && firstValue(query.result) === "error" ? (
        <p className="admin-users__notice admin-users__notice--error" role="alert">
          عملیات انجام نشد. کد: {firstValue(query.code) ?? "admin_user_operation_failed"}
        </p>
      ) : null}

      {!staffRead ? <section className="admin-users__create admin-users__protocol" aria-labelledby="create-user-heading">
        <h2 id="create-user-heading">تعریف حساب و انتصاب</h2>
        <p>مالک و مستأجر با شماره موبایل خود ثبت‌نام می‌کنند. تعریف حساب از پنل مرکزی فقط برای کارکنان داخلی و مدیران مجموعه‌های ثبت‌شده مجاز است.</p>
        <div className="admin-users__protocol-links">
          <Link href="/admin/users/internal-staff">انتصاب و اختیارات کارمند موجود</Link>
          <Link href="/admin/partners?kind=banks">مدیریت بانک‌ها</Link>
          <Link href="/admin/partners?kind=organizations">مدیریت سازمان‌ها</Link>
          <Link href="/admin/partners?kind=brokerages">مدیریت کارگزاری‌ها</Link>
        </div>
      </section> : null}
      {!staffRead && (provisioningEnabled() ? <AccountProvisioning query={query}/> : <section className="admin-users__state"><strong>تعریف حساب جدید</strong><p>این قابلیت هنوز در محیط اجرا فعال نیست.</p></section>)}

      <h2 className="admin-users__section-title">فهرست حساب‌های هویتی</h2>
      {canRead ? <form className="admin-users__search-form" action="/admin/users" method="get">
        <label htmlFor="user-search">جست‌وجو در کاربران</label>
        <input id="user-search" name="search" defaultValue={search} maxLength={120} placeholder="نام کاربری، نام یا ایمیل" />
        <button type="submit">جست‌وجو</button>
        {search ? <Link href="/admin/users">حذف جست‌وجو</Link> : null}
      </form> : null}

      {error ? (
        <UserLoadError error={error} />
      ) : response ? (
        <>
          <div className="admin-users__live-count">{response.items.length.toLocaleString("fa-IR")} حساب در این صفحه</div>
          <div className="admin-users__table-wrap">
            <table className="admin-users__live-table">
              <thead>
                <tr>
                  <th>نام کاربری</th>
                  <th>نام و نام خانوادگی</th>
                  <th>ایمیل</th>
                  {!staffRead ? <th>نوع درخواست تعریف</th> : null}
                  <th>وضعیت حساب</th>
                  <th>تاریخ ایجاد</th>
                  <th>عملیات</th>
                </tr>
              </thead>
              <tbody>
                {response.items.map((user) => (
                  <tr key={user.id}>
                    <td>
                      <strong>{user.username}</strong>
                      <small dir="ltr">{user.id}</small>
                      {user.isCurrent ? <small>حساب فعلی شما</small> : null}
                    </td>
                    <td><FullName firstName={user.firstName} lastName={user.lastName} /></td>
                    <td><bdi>{user.email || "ثبت نشده"}</bdi></td>
                    {!staffRead ? <td>{isProvisioningCategory(user.provisioningCategory) ? provisioningLabels[user.provisioningCategory] : "نوع تعریف تأیید نشده"}</td> : null}
                    <td>
                      <span className={`admin-users__status ${user.enabled ? "admin-users__status--active" : "admin-users__status--limited"}`}>
                        {user.enabled ? "فعال" : "غیرفعال"}
                      </span>
                    </td>
                    <td>{createdAt(user.createdTimestamp)}</td>
                    <td>
                      {staffRead ? <span>فقط مشاهده</span> : <div className="admin-users__row-actions">
                        {user.provisioningId && provisioningEnabled() ? <Link href={`/admin/users?provisioningId=${encodeURIComponent(user.provisioningId)}`}>پیگیری تعریف حساب</Link> : null}
                        {user.enabledAction === "onboarding" ? <small>فعال‌سازی عمومی مجاز نیست؛ پیگیری گردش کار</small> : null}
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
            <span>صفحهٔ {response.page.toLocaleString("fa-IR")}</span>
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
  );
}
