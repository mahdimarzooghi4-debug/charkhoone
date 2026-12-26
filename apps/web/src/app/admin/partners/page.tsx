import Link from "next/link";
import { randomUUID } from "node:crypto";
import { isAdminPreviewMode, PilotApiError, pilotApiRequest } from "@/lib/pilotOperations";
import { readAdminPanelAccess, type StaffDirectoryPermissions } from "@/lib/adminPanelAccess";
import { formatPartnerCode, isPartnerKind, listPartners, partnerKinds, partnerLabels, partnerRegistrationEnabled, type PartnerPage } from "@/lib/adminPartnerDirectory";
import PreviewPartners from "./PreviewPartners";
import DeletePartnerButton from "./DeletePartnerButton";
import { peopleWebEnabled } from "@/lib/adminPartnerPeople";
import { brokeragePeopleEnabled } from "@/lib/adminBrokeragePeople";

type Query = Record<string, string | string[] | undefined>;
function first(value: Query[string]) { return Array.isArray(value) ? value[0] : value; }

export default async function AdminPartnersPage({ searchParams }: { searchParams: Promise<Query> }) {
  if (isAdminPreviewMode()) return <PreviewPartners />;
  const access = await readAdminPanelAccess();
  if (access.mode === "denied") return <p role="alert">دسترسی تأیید نشد.</p>;
  const query = await searchParams;
  if (access.mode === "staff" && !Object.values(access.permissions).some(Boolean)) return <p role="alert">دسترسی تأیید نشد.</p>;
  if (access.mode === "staff") return <StaffPartnerDirectory query={query} permissions={access.permissions}/>;
  const requested = first(query.kind);
  const kind = isPartnerKind(requested) ? requested : "banks";
  const parsedPage = Number(first(query.page) ?? "1");
  const page = Number.isSafeInteger(parsedPage) && parsedPage >= 1 && parsedPage <= 10000 ? parsedPage : 1;
  let result: PartnerPage | undefined;
  let error: unknown;
  try { result = await listPartners(kind, page); } catch (caught) { error = caught; }
  const status = error instanceof PilotApiError ? error.status : undefined;
  const registration = partnerRegistrationEnabled() && result !== undefined;
  const kindName = kind === "banks" ? "بانک" : kind === "organizations" ? "سازمان" : "کارگزاری";
  const people = kind === "brokerages" ? brokeragePeopleEnabled() : peopleWebEnabled();
  const retryId = first(query.registrationId);
  const registrationId = retryId && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(retryId) ? retryId : randomUUID();

  return (
    <section className="admin-users admin-partner-directory" dir="rtl" data-name="Admin / Partner directory">
      <header className="admin-users__header">
        <div className="admin-users__heading"><h1>مدیریت همکاران</h1><p>ثبت و مدیریت بانک‌ها، سازمان‌ها و کارگزاری‌های همکار چارخونه</p></div>
      </header>
      <nav className="admin-directory-tabs" aria-label="نوع همکار">
        {partnerKinds.map(item => <Link key={item} href={`/admin/partners?kind=${item}`} aria-current={item === kind ? "page" : undefined}>{partnerLabels[item]}</Link>)}
      </nav>
      {first(query.result) === "registered" ? <p className="admin-users__notice" role="status">اطلاعات پایه ثبت شد. این ثبت به معنای فعال‌سازی یا فعال‌کردن دسترسی نیست.</p> : null}
      {first(query.result) === "error" ? <p className="admin-users__notice admin-users__notice--error" role="alert">ثبت تأیید نشد. می‌توانید دوباره تلاش کنید.</p> : null}
      {first(query.result) === "deleted" ? <p role="status">همکار حذف شد.</p> : null}
      {first(query.result) === "delete-conflict" ? <p role="alert">حذف ممکن نیست؛ همکار دارای سابقه وابسته، کارگزاری فعال یا شناسه بانکی بیرونی است.</p> : null}
      {first(query.result) === "delete-error" ? <p role="alert">حذف تأیید نشد. دوباره تلاش کنید.</p> : null}
      {error ? <section className="admin-users__state" role="alert">
        <strong>{status === 404 ? `فهرست ${partnerLabels[kind]} هنوز در محیط اجرا فعال نیست` : status === 401 || status === 403 ? "مجوز مشاهده همکاران تأیید نشد" : "فهرست همکاران در دسترس نیست"}</strong>
        <p>{status === 404 ? "پس از فعال‌سازی سرویس ثبت همکاران، فهرست و امکانات مجاز در همین صفحه قابل استفاده خواهند بود." : "ارتباط و دسترسی به سرویس را بررسی کنید و دوباره تلاش کنید."}</p>
        <Link href={`/admin/partners?kind=${kind}&page=${page}`}>تلاش مجدد</Link>
      </section> : null}
      {registration ? <section id="register-partner" className="admin-users__create">
        <h2>افزودن {kindName}</h2>
        <form action="/admin/api/partners/register" method="post" className="admin-users__create-form">
          <input type="hidden" name="kind" value={kind} />
          <input type="hidden" name="id" value={registrationId} />
          <label>نام {kindName}<input name="name" required maxLength={120} placeholder={`نام ${kindName} را وارد کنید`} /></label>
          <button type="submit">ثبت {kindName}</button>
        </form>
        <small>شناسه هفت‌رقمی همکار خودکار اختصاص داده می‌شود. ثبت اطلاعات پایه به معنای فعال‌سازی یا فعال‌کردن دسترسی نیست.</small>
      </section> : null}
      {result ? <>
        <div className="admin-partner-directory__list-heading"><h2>فهرست {partnerLabels[kind]}</h2><small>{result.items.length.toLocaleString("fa-IR")} همکار در این صفحه</small></div>
        {!registration || !people ? <p className="admin-partner-directory__note">{!registration ? "ثبت همکار در حال حاضر فعال نیست. " : ""}{!people ? "مدیریت مدیران و کارکنان هنوز فعال نشده است." : ""}</p> : null}
        <div className="admin-users__table-wrap"><table className="admin-users__live-table">
          <thead><tr><th>نام همکار</th><th>شناسه همکار</th>{kind === "brokerages" ? <th>وضعیت</th> : null}{people ? <th>مدیران و کارکنان</th> : null}{kind!=="organizations"&&<th>قراردادهای مالی</th>}{registration&&<th>عملیات</th>}</tr></thead>
          <tbody>{result.items.map(item => <tr key={item.id}><td><strong>{item.name}</strong></td><td><bdi className="admin-partner-directory__id">{formatPartnerCode(item.partnerCode, kind)}</bdi></td>
            {kind === "brokerages" ? <td>{item.isActive === true ? "فعال" : item.isActive === false ? "غیرفعال" : "نامشخص"}</td> : null}{people ? <td><Link href={`/admin/partners/${kind === "brokerages" ? "brokerage-people" : "people"}?kind=${kind}&partner=${encodeURIComponent(item.id)}`} className="admin-partner-directory__manage">مدیریت مدیران و کارکنان</Link></td> : null}{kind!=="organizations"&&<td><Link href={`/admin/partners/revenue-agreements?kind=${kind}&partner=${encodeURIComponent(item.id)}`}>قراردادهای مالی</Link></td>}{registration&&<td><DeletePartnerButton kind={kind} id={item.id} name={item.name}/></td>}</tr>)}
            {result.items.length === 0 ? <tr><td colSpan={(kind === "brokerages" ? 3 : 2) + (people ? 1 : 0) + (kind!=="organizations"?1:0) + (registration?1:0)} className="admin-users__empty-cell">همکاری برای نمایش وجود ندارد.</td></tr> : null}
          </tbody>
        </table></div>
        <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>
          {page > 1 ? <Link href={`/admin/partners?kind=${kind}&page=${page-1}`}>صفحه قبل</Link> : null}
          {result.hasMore && page < 10000 ? <Link href={`/admin/partners?kind=${kind}&page=${page+1}`}>صفحه بعد</Link> : null}
        </footer>
      </> : null}
    </section>
  );
}


async function StaffPartnerDirectory({ query, permissions }: { query: Query; permissions: StaffDirectoryPermissions }) {
  const permitted = partnerKinds.filter(kind => kind === "banks" ? permissions.canReadBanks :
    kind === "organizations" ? permissions.canReadOrganizations : permissions.canReadBrokerages);
  const requested = first(query.kind);
  const kind = requested === undefined ? permitted[0] : isPartnerKind(requested) && permitted.includes(requested) ? requested : undefined;
  const parsedPage = Number(first(query.page) ?? "1");
  const page = Number.isSafeInteger(parsedPage) && parsedPage >= 1 && parsedPage <= 10000 ? parsedPage : 1;
  let result: PartnerPage | undefined;
  if (kind) {
    try { result = await pilotApiRequest<PartnerPage>(`/api/v1/internal-staff/directories/${kind}?page=${page}&pageSize=25`); }
    catch { /* No fallback, even if permission was revoked after context read. */ }
  }
  return <section className="admin-users admin-partner-directory" dir="rtl" data-name="Admin / Partner directory">
    <header className="admin-users__header"><div className="admin-users__heading"><h1>مدیریت همکاران</h1><p>مشاهده فهرست همکاران در محدوده مجوز فعلی</p></div></header>
    <nav className="admin-directory-tabs" aria-label="نوع همکار">
      {permitted.map(item => <Link key={item} href={`/admin/partners?kind=${item}`} aria-current={item === kind ? "page" : undefined}>{partnerLabels[item]}</Link>)}
    </nav>
    {kind && result ? <>
      <div className="admin-users__table-wrap"><table className="admin-users__live-table">
        <thead><tr><th>نام همکار</th><th>شناسه همکار</th></tr></thead>
        <tbody>{result.items.map(item => <tr key={item.id}><td><strong>{item.name}</strong></td><td><bdi className="admin-partner-directory__id">{formatPartnerCode(item.partnerCode, kind)}</bdi></td></tr>)}
          {result.items.length === 0 ? <tr><td colSpan={2} className="admin-users__empty-cell">همکاری برای نمایش وجود ندارد.</td></tr> : null}
        </tbody>
      </table></div>
      <footer className="admin-users__live-footer"><span>صفحه {page.toLocaleString("fa-IR")}</span>
        {page > 1 ? <Link href={`/admin/partners?kind=${kind}&page=${page-1}`}>صفحه قبل</Link> : null}
        {result.hasMore && page < 10000 ? <Link href={`/admin/partners?kind=${kind}&page=${page+1}`}>صفحه بعد</Link> : null}
      </footer>
    </> : <p role="alert">دسترسی یا فهرست در دسترس نیست.</p>}
  </section>;
}
