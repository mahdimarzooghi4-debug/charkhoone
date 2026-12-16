import Link from "next/link";
import { internalStaffWebEnabled } from "@/lib/adminInternalStaff";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { getPlatformUsers, pilotApiRequest, PilotApiError, type PlatformUserListResponse } from "@/lib/pilotOperations";

type SearchParams = Promise<Record<string, string | string[] | undefined>>;

function firstValue(value: string | string[] | undefined) {
  return Array.isArray(value) ? value[0] : value;
}

function positiveInt(value: string | undefined, fallback: number) {
  const parsed = Number.parseInt(value ?? "", 10);
  return Number.isInteger(parsed) && parsed > 0 ? parsed : fallback;
}

function createdAt(timestamp: number | null) {
  if (!timestamp || !Number.isFinite(timestamp)) return "—";
  return new Intl.DateTimeFormat("fa-IR-u-ca-persian", {
    dateStyle: "short",
    timeZone: "UTC",
  }).format(new Date(timestamp));
}

function FullName({ firstName, lastName }: { firstName: string | null; lastName: string | null }) {
  return <>{[firstName, lastName].filter(Boolean).join(" ") || "—"}</>;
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
            ? "اتصال سرویس مدیریت کاربران به Keycloak هنوز روی API تنظیم نشده است."
            : "ارتباط امن پنل با سرویس هویت چارخونه برقرار نشد."}
      </p>
      {authError ? <Link href="/admin/login">ورود از مسیر OIDC</Link> : null}
      {apiError ? <small>کد: {apiError.code} · HTTP {apiError.status}</small> : null}
    </section>
  );
}

export default async function AdminUsersPage({ searchParams }: { searchParams: SearchParams }) {
  const access = await readAdminPanelAccess();
  if (access.mode === "denied" || (access.mode === "staff" && !access.operations.canReadUserDirectory && !access.operations.canCreateUser))
    return <p role="alert">دسترسی تأیید نشد.</p>;
  const staffRead = access.mode === "staff";
  const staffManagementEnabled = internalStaffWebEnabled();
  const canRead = access.mode === "admin" || (access.mode === "staff" && access.operations.canReadUserDirectory);
  const canCreate = access.mode === "admin" || (access.mode === "staff" && access.operations.canCreateUser);
  const query = await searchParams;
  const search = (firstValue(query.search) ?? "").trim().slice(0, 120);
  const page = positiveInt(firstValue(query.page), 1);
  let response: PlatformUserListResponse | undefined;
  let error: unknown;

  try {
    if (canRead) response = staffRead ? await pilotApiRequest<PlatformUserListResponse>(
      `/api/v1/internal-staff/operations/users?${new URLSearchParams({search, page: String(page), pageSize: "25"})}`) :
      await getPlatformUsers(search, page, 25);
  } catch (caught) {
    error = caught;
  }

  return (
    <section className="admin-users admin-users--central-directory" data-name="Admin / Users">
      <header className="admin-users__header">
        <div className="admin-users__heading">
          <h1>مدیریت کاربران</h1>
          <p>حساب‌های واقعی قلمرو مستقل چارخونه</p>
        </div>
      </header>
      {!staffRead ? <nav className="admin-users__management-nav" aria-label="مدیریت کاربران و کارکنان">
        <Link href="/admin/users" aria-current="page">حساب‌های کاربران</Link>
        <Link href="/admin/users/internal-staff">کارکنان داخلی و اختیارات</Link>
        {!staffManagementEnabled ? <small>مدیریت کارکنان هنوز در محیط اجرا فعال نشده است.</small> : null}
      </nav> : null}

      {canCreate && firstValue(query.result) === "created" ? (
        <p className="admin-users__notice" role="status">
          حساب ساخته شد. برای ورود، کاربر باید رمز خود را از مسیر امن تنظیم کند؛ ارسال پیامک هنوز متصل نیست.
        </p>
      ) : null}
      {!staffRead && firstValue(query.result) === "updated" ? (
        <p className="admin-users__notice" role="status">وضعیت حساب به‌روزرسانی شد.</p>
      ) : null}
      {canCreate && firstValue(query.result) === "error" ? (
        <p className="admin-users__notice admin-users__notice--error" role="alert">
          عملیات انجام نشد. کد: {firstValue(query.code) ?? "admin_user_operation_failed"}
        </p>
      ) : null}

      {canCreate ? <section className="admin-users__create" aria-labelledby="create-user-heading">
        <div>
          <h2 id="create-user-heading">تعریف کاربر</h2>
          <p>این کار فقط حساب هویتی می‌سازد و نقش مدیریتی به آن نمی‌دهد.</p>
        </div>
        <form action="/admin/api/users" method="post" className="admin-users__create-form">
          <label>
            نام کاربری
            <input name="username" autoComplete="off" required minLength={3} maxLength={120} />
          </label>
          <label>
            ایمیل، در صورت وجود
            <input name="email" type="email" autoComplete="email" maxLength={254} />
          </label>
          <label>
            نام
            <input name="firstName" maxLength={100} />
          </label>
          <label>
            نام خانوادگی
            <input name="lastName" maxLength={100} />
          </label>
          <button type="submit">ساخت حساب</button>
        </form>
        <small>بعد از ساخت، رمز ورود باید از مسیر امن تنظیم شود. رمز یا کد یک‌بارمصرف در این صفحه جمع‌آوری نمی‌شود.</small>
      </section> : null}

      {canRead ? <form className="admin-users__search-form" action="/admin/users" method="get">
        <label htmlFor="user-search">جست‌وجو در کاربران</label>
        <input id="user-search" name="search" defaultValue={search} maxLength={120} placeholder="نام کاربری، نام یا ایمیل" />
        <button type="submit">جست‌وجو</button>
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
                  <th>وضعیت</th>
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
                    </td>
                    <td><FullName firstName={user.firstName} lastName={user.lastName} /></td>
                    <td dir="ltr">{user.email || "—"}</td>
                    <td>
                      <span className={`admin-users__status ${user.enabled ? "admin-users__status--active" : "admin-users__status--limited"}`}>
                        {user.enabled ? "فعال" : "غیرفعال"}
                      </span>
                    </td>
                    <td>{createdAt(user.createdTimestamp)}</td>
                    <td>
                      {staffRead ? <span>فقط مشاهده</span> : <form action={`/admin/api/users/${encodeURIComponent(user.id)}/enabled`} method="post">
                        <input type="hidden" name="enabled" value={user.enabled ? "false" : "true"} />
                        <button className="admin-users__toggle" type="submit">
                          {user.enabled ? "غیرفعال‌کردن" : "فعال‌کردن"}
                        </button>
                      </form>}
                    </td>
                  </tr>
                ))}
                {response.items.length === 0 ? (
                  <tr><td colSpan={6} className="admin-users__empty-cell">کاربری با این مشخصات پیدا نشد.</td></tr>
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
