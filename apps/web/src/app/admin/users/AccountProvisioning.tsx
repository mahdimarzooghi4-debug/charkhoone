import Link from "next/link";
import { randomUUID } from "node:crypto";
import { adminUserDigits } from "@/lib/adminUserDisplay";
import ProvisioningMobileField from "./ProvisioningMobileField";
import { isUuid } from "@/lib/adminPartnerPeople";
import { formatPartnerCode, listPartners, type PartnerPage } from "@/lib/adminPartnerDirectory";
import { isProvisioningCategory, provisioningCategories, provisioningLabels, provisioningPartnerKind, readProvisioning, listProvisioning, provisioningStatus, scopedStaffProvisioningEnabled, type ProvisioningResult } from "@/lib/adminAccountProvisioning";

type Query = Record<string,string|string[]|undefined>;
function first(value: Query[string]) { return Array.isArray(value)?value[0]:value; }

export default async function AccountProvisioning({query}:{query:Query}) {
  const requested = first(query.provisioningId);
  if (isUuid(requested)) {
    let record: ProvisioningResult|undefined;
    try { record = await readProvisioning(requested); } catch { /* no success from URL or failed request */ }
    const label = record?.activationState === "activated" ? "فعال‌سازی اولیه حساب ثبت شد" : record?.activationState === "pending" || record?.activationState === "unknown" ? "وضعیت فعال‌سازی هنوز مشخص نیست" : record?.state === "created" ? (record.passwordConfirmed === true ? "ثبت رمز شخصی تأیید شد؛ حساب در انتظار فعال‌سازی است" : "حساب ایجاد شد؛ در انتظار احراز هویت صاحب حساب")
      : record?.state === "conflict" ? "این حساب با اطلاعات واردشده قابل ایجاد نیست."
      : "نتیجه درخواست هنوز مشخص نیست. وضعیت را دوباره بررسی کنید.";
    const kind = record && provisioningPartnerKind(record.category);
    return <section className="admin-users__create admin-users__provisioning">
      <h2>مراحل راه‌اندازی</h2>
      {record ? <p>{provisioningLabels[record.category]}{record.staffDisplayName?" — "+record.staffDisplayName:null}</p> : null}
      {record ? <ol className="admin-users__steps" aria-label="مراحل تعریف حساب">
        <li data-done={record.state==="created"}>ایجاد حساب</li>
        <li data-done={record.passwordConfirmed===true}>تأیید موبایل و ثبت رمز توسط صاحب حساب</li>
        <li data-done={record.activationState==="activated" && record.accountState==="enabled"}>فعال‌سازی حساب</li>
        <li data-done={isUuid(record.internalUserId)}>اتصال حساب به چارخونه</li>
        <li>تعیین سمت و دسترسی</li>
      </ol> : null}
      <h3>وضعیت درخواست</h3><p role="status">{label}</p>
      {record?.state === "created" && record.mobileRegistered === true && record.mobileVerified === false ? <p>شماره موبایل ثبت شده ولی هنوز توسط صاحب حساب تأیید نشده است.</p>:null}
      {record?.state === "created" && record.passwordConfirmed === true ? <p>ثبت رمز شخصی توسط صاحب حساب تأیید شده است.</p>:null}
      {record?.state === "created" ? <p>{record.activationState === "activated" ? "فعال‌سازی حساب به معنای انتصاب یا فعال‌کردن دسترسی نیست." : "حساب هنوز برای ورود فعال نشده و اختیارات مدیریتی اعطا نشده است."}</p>:null}
      {record?.activationAvailable === true && record.activationState === "not_started" ? <form action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={requested}/><input type="hidden" name="action" value="activate"/>
        <button className="admin-flow-button admin-flow-button--primary" type="submit">فعال‌سازی حساب تأییدشده</button>
      </form>:null}
      {record?.activationState === "activated" ? <p>وضعیت فعلی حساب: {record.accountState === "enabled" ? "فعال" : record.accountState === "disabled" ? "غیرفعال" : "نامشخص"}</p>:null}
      {record?.bindingAvailable === true ? <form action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={requested}/><input type="hidden" name="action" value="bind"/>
        <button className="admin-flow-button admin-flow-button--primary" type="submit">اتصال همین حساب به چارخونه</button>
      </form>:null}
      {isUuid(record?.internalUserId) ? <p>اتصال حساب تأیید شد.</p>:null}
      <div className="admin-flow-actions"><Link className="admin-flow-button admin-flow-button--secondary" href={"/admin/users?provisioningId="+requested}>بررسی دوباره وضعیت</Link>
      {record?.category!=="brokerage-staff" && record?.activationState === "activated" && record.accountState === "enabled" && isUuid(record.internalUserId) && kind && isUuid(record.partnerId) ? <Link className="admin-flow-button admin-flow-button--primary" href={`/admin/partners/${kind==="brokerages"?"brokerage-people":"people"}?kind=${kind}&partner=${record.partnerId}&provisioningId=${requested}`}>{record.category==="bank-staff"||record.category==="organization-staff"?"معرفی کارمند مجموعه":"تعیین مدیر مجموعه"}</Link>:null}
      {record?.activationState === "activated" && record.accountState === "enabled" && isUuid(record.internalUserId) && !kind ? <Link className="admin-flow-button admin-flow-button--primary" href={`/admin/users/internal-staff?provisioningId=${requested}`}>تعیین سمت و دسترسی کارمند</Link>:null}
      <Link className="admin-flow-button admin-flow-button--secondary" href="/admin/users?view=requests">بازگشت به درخواست‌ها ‹</Link></div>
    </section>;
  }
  const raw = first(query.category);
  const category = isProvisioningCategory(raw) && raw!=="brokerage-staff" && (scopedStaffProvisioningEnabled() || (raw!=="bank-staff"&&raw!=="organization-staff")) ? raw : "internal-staff";
  const kind = provisioningPartnerKind(category);
  const parsed = Number(first(query.partnerPage)??"1");
  const page = Number.isSafeInteger(parsed)&&parsed>=1&&parsed<=10000?parsed:1;
  let partners: PartnerPage|undefined;
  if (kind) try { partners=await listPartners(kind,page); } catch { /* no sample or arbitrary ID */ }
  const url = "/admin/users?category="+category;
  return <section className="admin-users__create admin-users__provisioning admin-user-create-workspace">
    <h2>۱. نوع حساب</h2><p className="admin-user-history-subtitle">مالک و مستأجر خودشان ثبت‌نام می‌کنند.</p>
    <nav className="admin-user-category-cards" aria-label="نوع حساب">
      {provisioningCategories.filter(key=>key!=="brokerage-staff"&&(scopedStaffProvisioningEnabled()||(key!=="bank-staff"&&key!=="organization-staff"))).map(key=><Link key={key} href={"/admin/users?category="+key} aria-current={key===category?"page":undefined}><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true">{key==="internal-staff"?<><circle cx="12" cy="8" r="4"/><path d="M4 21v-2a8 8 0 0 1 16 0v2"/></>:key==="bank-manager"?<><rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 10h18"/></>:key==="organization-manager"?<><rect x="4" y="3" width="16" height="18" rx="2"/><path d="M8 8h8M8 12h8M8 16h6"/></>:<path d="M4 3v18h17M8 17v-6m5 6V7m5 10V4"/>}</svg><strong>{provisioningLabels[key]}</strong>{key===category?<span aria-hidden="true">✓</span>:null}</Link>)}
    </nav>
    <h2 className="admin-user-form-title">۲. مشخصات حساب</h2>
    {kind && !partners ? <p role="alert">فهرست مجموعه‌ها در دسترس نیست؛ دوباره تلاش کنید. <Link href={url}>تلاش مجدد</Link></p> : kind && partners?.items.length===0 ? <p>هنوز مجموعه‌ای از این نوع ثبت نشده است. <Link href={"/admin/partners?kind="+kind}>ثبت مجموعه</Link></p> :
      <form className="admin-users__create-form" action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={randomUUID()}/><input type="hidden" name="category" value={category}/>
        {kind ? <label>مجموعه *<select name="partnerId" required defaultValue=""><option value="" disabled>انتخاب مجموعه</option>
          {partners?.items.map(item=><option key={item.id} value={item.id}>{adminUserDigits(item.name)} — {adminUserDigits(formatPartnerCode(item.partnerCode,kind))}</option>)}</select></label>:null}
        <label>نام کاربری *<input name="username" required minLength={3} maxLength={120} placeholder="bank-manager" autoComplete="off"/></label>
        <ProvisioningMobileField/>
        <label>نام<input name="firstName" required={category==="bank-staff"||category==="organization-staff"} maxLength={100} placeholder="نام صاحب حساب"/></label>
        <label>نام خانوادگی<input name="lastName" required={category==="bank-staff"||category==="organization-staff"} maxLength={100} placeholder="نام خانوادگی صاحب حساب"/></label>
        <label>ایمیل (اختیاری)<input name="email" type="email" maxLength={254} placeholder="example@email.ir"/></label>
        <div className="admin-user-setup-note"><strong>صاحب حساب، موبایل خود را تأیید و رمز شخصی‌اش را انتخاب می‌کند.</strong><p>پس از آن، حساب را فعال و دسترسی‌هایش را مشخص کنید. مدیران با نام کاربری و رمز عبور شخصی وارد می‌شوند؛ رمز یا کد تأیید در اختیار مدیر سامانه قرار نمی‌گیرد.</p></div>
        <div className="admin-user-form-actions"><button type="submit">ایجاد حساب <span aria-hidden="true">＋</span></button><Link href="/admin/users" className="admin-user-secondary">انصراف</Link></div>
      </form>}
    {kind && partners ? <nav className="admin-users__management-nav">
      {page>1?<Link href={url+"&partnerPage="+(page-1)}>مجموعه‌های قبلی</Link>:null}
      {partners.hasMore&&page<10000?<Link href={url+"&partnerPage="+(page+1)}>مجموعه‌های بعدی</Link>:null}
    </nav>:null}
  </section>;
}

export async function ProvisioningHistory({query}:{query:Query}) {
  const raw = Number(first(query.requestPage)??"1");
  const page = Number.isSafeInteger(raw)&&raw>=1&&raw<=10000?raw:1;
  let records: Awaited<ReturnType<typeof listProvisioning>>|undefined;
  try { records = await listProvisioning(page); } catch { /* do not display a false empty list */ }
  return <section className="admin-users__create admin-users__provisioning" id="account-requests">
    <h2>درخواست‌های راه‌اندازی حساب</h2><p className="admin-user-history-subtitle">ببینید هر درخواست در کدام مرحله است و اقدام بعدی چیست.</p>
    {!records ? <p role="alert">سوابق درخواست‌ها در دسترس نیست؛ دوباره تلاش کنید.</p> :
    records.items.length===0 ? <p>۰ درخواست در این صفحه</p> : <div className="admin-users__table-wrap">
      <table className="admin-users__live-table admin-users__request-table">
        <thead><tr><th>نوع حساب</th><th>مجموعه</th><th>وضعیت راه‌اندازی</th><th>تاریخ درخواست</th><th>اقدام بعدی</th></tr></thead>
        <tbody>{records.items.map(row=><tr key={row.id}>
          <td>{provisioningLabels[row.category]}{row.staffDisplayName?" — "+row.staffDisplayName:null}</td>
          <td>{adminUserDigits(row.partnerName ?? (row.category === "internal-staff" ? "چارخونه" : "نام مجموعه در دسترس نیست"))}</td>
          <td><span className={"admin-users__status "+(row.activationState==="activated"?"admin-users__status--active":"admin-users__status--pending")}>{provisioningStatus(row)}</span></td>
          <td>{adminUserDigits(new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(row.requestedAtUtc)))}</td>
          <td><Link className="admin-user-secondary" href={"/admin/users?provisioningId="+row.id}>مشاهده مراحل <span dir="ltr" aria-hidden="true">‹</span></Link></td>
        </tr>)}</tbody>
      </table>
    </div>}
    <footer className="admin-users__live-footer">
      {page>1?<Link href={"/admin/users?view=requests&requestPage="+(page-1)+"#account-requests"}>درخواست‌های قبلی</Link>:null}
      {records?.hasMore&&page<10000?<Link href={"/admin/users?view=requests&requestPage="+(page+1)+"#account-requests"}>درخواست‌های بعدی</Link>:null}
    </footer>
    <div className="admin-user-history-steps"><h3>مسیر راه‌اندازی حساب</h3><ol>{["ایجاد حساب","تأیید موبایل و رمز","فعال‌سازی","اتصال حساب","تعیین سمت و دسترسی"].map((label,i)=><li key={label}><span>{adminUserDigits(String(i+1))}</span>{label}</li>)}</ol></div>
  </section>;
}
