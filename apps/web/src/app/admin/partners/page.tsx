import Link from "next/link";
import { randomUUID } from "node:crypto";
import { isAdminPreviewMode, PilotApiError } from "@/lib/pilotOperations";
import { isPartnerKind, listPartners, partnerKinds, partnerLabels, partnerRegistrationEnabled, type PartnerPage } from "@/lib/adminPartnerDirectory";
import PreviewPartners from "./PreviewPartners";
import { peopleWebEnabled } from "@/lib/adminPartnerPeople";
import { brokeragePeopleEnabled } from "@/lib/adminBrokeragePeople";

type Query = Record<string, string | string[] | undefined>;
function first(value: Query[string]) { return Array.isArray(value) ? value[0] : value; }

export default async function AdminPartnersPage({ searchParams }: { searchParams: Promise<Query> }) {
  if (isAdminPreviewMode()) return <PreviewPartners />;
  const query = await searchParams;
  const requested = first(query.kind);
  const kind = isPartnerKind(requested) ? requested : "banks";
  const parsedPage = Number(first(query.page) ?? "1");
  const page = Number.isSafeInteger(parsedPage) && parsedPage >= 1 && parsedPage <= 10000 ? parsedPage : 1;
  let result: PartnerPage | undefined;
  let error: unknown;
  try { result = await listPartners(kind, page); } catch (caught) { error = caught; }
  const status = error instanceof PilotApiError ? error.status : undefined;
  const registration = partnerRegistrationEnabled() && result !== undefined;
  const people = kind === "brokerages" ? brokeragePeopleEnabled() : peopleWebEnabled();
  const retryId = first(query.registrationId);
  const registrationId = retryId && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(retryId) ? retryId : randomUUID();

  return (
    <section className="admin-users" dir="rtl" data-name="Admin / Partner directory">
      <header className="admin-users__header">
        <div className="admin-users__heading"><h1>همکاران</h1><p>فهرست ثبت‌شده بانک‌ها، سازمان‌ها و کارگزاری‌ها</p></div>
      </header>
      <nav className="admin-directory-tabs" aria-label="نوع همکار">
        {partnerKinds.map(item => <Link key={item} href={`/admin/partners?kind=${item}`} aria-current={item === kind ? "page" : undefined}>{partnerLabels[item]}</Link>)}
      </nav>
      {first(query.result) === "registered" ? <p className="admin-users__notice" role="status">اطلاعات پایه ثبت شد. این ثبت به معنای فعال‌سازی یا اعطای مجوز نیست.</p> : null}
      {first(query.result) === "error" ? <p className="admin-users__notice admin-users__notice--error" role="alert">ثبت تأیید نشد. برای تلاش مجدد همان شناسه ثبت را نگه دارید.</p> : null}
      {error ? <section className="admin-users__state" role="alert">
        <strong>{status === 404 ? "این بخش هنوز فعال نشده است" : status === 401 || status === 403 ? "دسترسی تأیید نشد" : "فهرست در دسترس نیست"}</strong>
        <p>اطلاعات نمونه جایگزین داده‌های واقعی نمی‌شود.</p>
      </section> : null}
      {registration ? <section className="admin-users__create">
        <h2>ثبت {kind === "banks" ? "بانک" : kind === "organizations" ? "سازمان" : "کارگزاری"}</h2>
        <form action="/admin/api/partners/register" method="post" className="admin-users__create-form">
          <input type="hidden" name="kind" value={kind} />
          <label>شناسه ثبت<input name="id" value={registrationId} readOnly dir="ltr" /></label>
          <label>نام نمایشی<input name="name" required maxLength={120} /></label>
          {kind === "banks" ? <label>شناسه موجود بانک<input name="bankId" required maxLength={128} dir="ltr" /></label> : null}
          <button type="submit">ثبت اطلاعات پایه</button>
        </form>
        <small>بدون اتصال مالی، تعریف قرارداد، فعال‌سازی یا تعیین دسترسی.</small>
      </section> : null}
      {result ? <>
        <div className="admin-users__table-wrap"><table className="admin-users__live-table">
          <thead><tr><th>نام همکار</th><th>شناسه</th>{kind === "banks" ? <th>شناسه بانک</th> : null}{kind === "brokerages" ? <th>وضعیت</th> : null}{people ? <th>مدیران و کارکنان</th> : null}</tr></thead>
          <tbody>{result.items.map(item => <tr key={item.id}><td>{item.name}</td><td dir="ltr">{item.id}</td>
            {kind === "banks" ? <td dir="ltr">{item.bankId}</td> : null}
            {kind === "brokerages" ? <td>{item.isActive === true ? "فعال" : "غیرفعال"}</td> : null}{people ? <td><Link href={`/admin/partners/${kind === "brokerages" ? "brokerage-people" : "people"}?kind=${kind}&partner=${encodeURIComponent(item.id)}`}>مدیریت</Link></td> : null}</tr>)}
            {result.items.length === 0 ? <tr><td colSpan={(kind === "organizations" ? 2 : 3) + (people ? 1 : 0)}>هنوز رکوردی ثبت نشده است.</td></tr> : null}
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
