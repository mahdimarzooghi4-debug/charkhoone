import Link from "next/link";
import { randomUUID } from "node:crypto";
import { isUuid } from "@/lib/adminPartnerPeople";
import { listPartners, type PartnerPage } from "@/lib/adminPartnerDirectory";
import { isProvisioningCategory, provisioningCategories, provisioningLabels, provisioningPartnerKind, readProvisioning, type ProvisioningResult } from "@/lib/adminAccountProvisioning";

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
    return <section className="admin-users__create">
      <h3>نتیجه درخواست تعریف حساب</h3><p role="status">{label}</p>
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
  return <section className="admin-users__create">
    <h3>ساخت حساب جدید</h3>
    <nav className="admin-users__management-nav" aria-label="نوع حساب">
      {provisioningCategories.map(key=><Link key={key} href={"/admin/users?category="+key} aria-current={key===category?"page":undefined}>{provisioningLabels[key]}</Link>)}
    </nav>
    {kind && !partners?.items.length ? <p role="alert">مجموعه ثبت‌شده قابل انتخاب نیست.</p> :
      <form className="admin-users__create-form" action="/admin/api/users/provisioning" method="post">
        <input type="hidden" name="id" value={randomUUID()}/><input type="hidden" name="category" value={category}/>
        {kind ? <label>مجموعه ثبت‌شده<select name="partnerId" required defaultValue=""><option value="" disabled>انتخاب مجموعه</option>
          {partners?.items.map(item=><option key={item.id} value={item.id}>{item.name}</option>)}</select></label>:null}
        <label>نام کاربری<input name="username" required minLength={3} maxLength={120} autoComplete="off"/></label>
        <label>شماره موبایل شخص<input name="mobile" type="tel" inputMode="tel" dir="ltr" required maxLength={11} placeholder="09xxxxxxxxx" autoComplete="off"/></label>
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
  </section>;
}
