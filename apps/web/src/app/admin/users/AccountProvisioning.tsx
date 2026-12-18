import Link from "next/link";
import { randomUUID } from "node:crypto";
import { isUuid } from "@/lib/adminPartnerPeople";
import { formatPartnerCode, listPartners, type PartnerPage } from "@/lib/adminPartnerDirectory";
import { isProvisioningCategory, provisioningCategories, provisioningLabels, provisioningPartnerKind, readProvisioning, listProvisioning, provisioningStatus, type ProvisioningResult } from "@/lib/adminAccountProvisioning";

type Query = Record<string,string|string[]|undefined>;
function first(value: Query[string]) { return Array.isArray(value)?value[0]:value; }

export default async function AccountProvisioning({query}:{query:Query}) {
  const requested = first(query.provisioningId);
  if (isUuid(requested)) {
    let record: ProvisioningResult|undefined;
    try { record = await readProvisioning(requested); } catch { /* no success from URL or failed request */ }
    const label = record?.activationState === "activated" ? "فعال‌سازی اولیه حساب ثبت شد" : record?.activationState === "pending" || record?.activationState === "unknown" ? "نتیجه فعال‌سازی قطعی نیست؛ نیازمند بررسی" : record?.state === "created" ? (record.passwordConfirmed === true ? "رمز شخصی تأیید شد؛ در انتظار فعال‌سازی حساب" : "حساب غیرفعال ایجاد شد؛ در انتظار احراز هویت شخص")
      : record?.state === "conflict" ? "ایجاد حساب با تعارض مواجه شد"
      : "نتیجه قطعی در دسترس نیست؛ ارسال خودکار مجدد انجام نمی‌شود.";
    const kind = record && provisioningPartnerKind(record.category);
    return <section className="admin-users__create admin-users__provisioning">
      <h2>پیگیری تعریف حساب</h2>
      {record ? <p>{provisioningLabels[record.category]}</p> : null}
      {record ? <ol className="admin-users__steps" aria-label="مراحل تعریف حساب">
        <li data-done={record.state==="created"}>ایجاد حساب</li>
        <li data-done={record.passwordConfirmed===true}>تأیید موبایل و رمز شخصی</li>
        <li data-done={record.activationState==="activated" && record.accountState==="enabled"}>فعال‌سازی حساب</li>
        <li data-done={isUuid(record.internalUserId)}>اتصال هویت داخلی</li>
        <li>انتصاب و تعیین اختیار (مسیر مستقل)</li>
      </ol> : null}
      <h3>وضعیت درخواست</h3><p role="status">{label}</p>
      <p>شناسه درخواست: <bdi>{requested}</bdi></p>
      {record?.subject ? <p>شناسه حساب: <bdi>{record.subject}</bdi></p>:null}
      {record?.state === "created" && record.mobileRegistered === true && record.mobileVerified === false ? <p>شماره موبایل ثبت شده ولی هنوز توسط صاحب حساب تأیید نشده است.</p>:null}
      {record?.state === "created" && record.passwordConfirmed === true ? <p>تأیید ثبت رمز و شماره موبایل از سامانه هویت دریافت شده است.</p>:null}
      {record?.state === "created" ? <p>{record.activationState === "activated" ? "ثبت فعال‌سازی به معنای انتصاب یا اعطای نقش نیست؛ وضعیت فعلی ورود در سامانه هویت کنترل می‌شود." : "این حساب هنوز مجوز ورود یا نقش مدیریتی تأییدشده ندارد."}</p>:null}
      {record?.activationAvailable === true && record.activationState === "not_started" ? <form action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={requested}/><input type="hidden" name="action" value="activate"/>
        <button type="submit">فعال‌سازی حساب تأییدشده</button>
      </form>:null}
      {record?.activationState === "activated" ? <p>وضعیت فعلی حساب: {record.accountState === "enabled" ? "فعال" : record.accountState === "disabled" ? "غیرفعال" : "نامشخص"}</p>:null}
      {record?.bindingAvailable === true ? <form action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={requested}/><input type="hidden" name="action" value="bind"/>
        <button type="submit">اتصال هویت داخلی همین حساب</button>
      </form>:null}
      {isUuid(record?.internalUserId) ? <p>هویت داخلی تأیید شد: <bdi>{record.internalUserId}</bdi></p>:null}
      <Link href={"/admin/users?provisioningId="+requested}>بررسی دوباره وضعیت</Link>
      {record?.activationState === "activated" && record.accountState === "enabled" && isUuid(record.internalUserId) && kind && isUuid(record.partnerId) ? <Link href={`/admin/partners/${kind==="brokerages"?"brokerage-people":"people"}?kind=${kind}&partner=${record.partnerId}&provisioningId=${requested}`}>ادامه به معرفی مدیر همین مجموعه</Link>:null}
      {record?.activationState === "activated" && record.accountState === "enabled" && isUuid(record.internalUserId) && !kind ? <Link href={`/admin/users/internal-staff?provisioningId=${requested}`}>ادامه به معرفی کارمند و تعیین اختیارات</Link>:null}
      <Link href="/admin/users">بازگشت به فهرست</Link>
    </section>;
  }
  const raw = first(query.category);
  const category = isProvisioningCategory(raw) ? raw : "internal-staff";
  const kind = provisioningPartnerKind(category);
  const parsed = Number(first(query.partnerPage)??"1");
  const page = Number.isSafeInteger(parsed)&&parsed>=1&&parsed<=10000?parsed:1;
  let partners: PartnerPage|undefined;
  if (kind) try { partners=await listPartners(kind,page); } catch { /* no sample or arbitrary ID */ }
  const url = "/admin/users?category="+category;
  return <>
    <section className="admin-users__create admin-users__provisioning">
    <h2>تعریف حساب جدید</h2>
    <nav className="admin-users__management-nav admin-users__category-nav" aria-label="نوع حساب">
      {provisioningCategories.map(key=><Link key={key} href={"/admin/users?category="+key} aria-current={key===category?"page":undefined}>{provisioningLabels[key]}</Link>)}
    </nav>
    {kind && !partners?.items.length ? <p role="alert">مجموعه ثبت‌شده قابل انتخاب نیست.</p> :
      <form className="admin-users__create-form" action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={randomUUID()}/><input type="hidden" name="category" value={category}/>
        {kind ? <label>مجموعه ثبت‌شده<select name="partnerId" required defaultValue=""><option value="" disabled>انتخاب مجموعه</option>
          {partners?.items.map(item=><option key={item.id} value={item.id}>{item.name} — {formatPartnerCode(item.partnerCode,kind)}</option>)}</select></label>:null}
        <label>نام کاربری (الزامی)<input name="username" required minLength={3} maxLength={120} autoComplete="off"/></label>
        <label>شماره موبایل شخص<input name="mobile" type="tel" inputMode="tel" dir="ltr" required minLength={11} maxLength={11} placeholder="09xxxxxxxxx" autoComplete="off"/></label>
        <label>ایمیل (اختیاری)<input name="email" type="email" maxLength={254}/></label>
        <label>نام<input name="firstName" maxLength={100}/></label>
        <label>نام خانوادگی<input name="lastName" maxLength={100}/></label>
        <button type="submit">ساخت حساب در انتظار احراز هویت</button>
      </form>}
    {kind && partners ? <nav className="admin-users__management-nav">
      {page>1?<Link href={url+"&partnerPage="+(page-1)}>مجموعه‌های قبلی</Link>:null}
      {partners.hasMore&&page<10000?<Link href={url+"&partnerPage="+(page+1)}>مجموعه‌های بعدی</Link>:null}
    </nav>:null}
    <small>رمز عبور و کد پیامک توسط ادمین تعیین یا دریافت نمی‌شوند. شماره ثبت‌شده فقط برای احراز هویت بعدی شخص است؛ ایجاد حساب به معنای تأیید شماره، انتصاب یا فعال‌سازی نیست.</small>
  </section>
  <ProvisioningHistory query={query}/>
  </>;
}

async function ProvisioningHistory({query}:{query:Query}) {
  const raw = Number(first(query.requestPage)??"1");
  const page = Number.isSafeInteger(raw)&&raw>=1&&raw<=10000?raw:1;
  let records: Awaited<ReturnType<typeof listProvisioning>>|undefined;
  try { records = await listProvisioning(page); } catch { /* do not display a false empty list */ }
  return <section className="admin-users__create admin-users__provisioning" id="account-requests">
    <h2>درخواست‌های تعریف حساب من</h2>
    {!records ? <p role="alert">سوابق درخواست‌ها در دسترس نیست؛ دوباره تلاش کنید.</p> :
    records.items.length===0 ? <p>۰ درخواست در این صفحه</p> : <div className="admin-users__table-wrap">
      <table className="admin-users__live-table admin-users__request-table">
        <thead><tr><th>نوع تعریف</th><th>مجموعه</th><th>تاریخ درخواست</th><th>وضعیت گردش کار</th><th>پیگیری</th></tr></thead>
        <tbody>{records.items.map(row=><tr key={row.id}>
          <td>{provisioningLabels[row.category]}<small dir="ltr">{row.id}</small></td>
          <td>{row.partnerName ?? (row.category === "internal-staff" ? "چارخونه" : "نام مجموعه در دسترس نیست")}</td>
          <td>{new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(row.requestedAtUtc))}</td>
          <td><span className="admin-users__status admin-users__status--pending">{provisioningStatus(row)}</span></td>
          <td><Link href={"/admin/users?provisioningId="+row.id}>مشاهده مراحل</Link></td>
        </tr>)}</tbody>
      </table>
    </div>}
    <footer className="admin-users__live-footer">
      {page>1?<Link href={"/admin/users?requestPage="+(page-1)+"#account-requests"}>درخواست‌های قبلی</Link>:null}
      {records?.hasMore&&page<10000?<Link href={"/admin/users?requestPage="+(page+1)+"#account-requests"}>درخواست‌های بعدی</Link>:null}
    </footer>
  </section>;
}
