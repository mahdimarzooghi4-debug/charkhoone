import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import SettingsTabs from "./SettingsTabs";
import { readSettingsHealth, settingsHealthLabel, readGeneralSettings, type SettingsSnapshot, type GeneralSettings, type SettingsHealth } from "@/lib/adminSettings";

const environmentNames: Record<string, string> = { Production: "عملیاتی", Staging: "آزمایشی", Development: "توسعه" };
const environmentName = (value: string | undefined) => value && Object.hasOwn(environmentNames, value) ? environmentNames[value] : "نامشخص";

const previewMetrics = [
  { label: "محیط عملیاتی", value: "عملیاتی", note: "محیط نمونه در طرح مرجع" },
  { label: "وضعیت پلتفرم", value: "آنلاین", note: "وضعیت نمونه در طرح مرجع" },
  { label: "حالت نگهداری", value: "غیرفعال", note: "آخرین نگهداری نمونه: ۱۴۰۵/۰۵/۲۱" },
  { label: "نیازمند اقدام", value: "۲ مورد", note: "نمونه هشدار سرویس و کلید دسترسی" },
] as const;
const services = [
  { name: "ورود و ثبت‌نام", time: "امروز ۱۴:۳۲", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "احراز هویت", time: "امروز ۱۴:۲۸", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "پرونده‌ها", time: "امروز ۱۴:۳۰", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "پرداخت‌ها", time: "امروز ۱۴:۳۱", status: "فعال", tone: "success", action: "محدود کردن" },
  { name: "پیام‌ها و اعلان‌ها", time: "امروز ۱۴:۲۰", status: "محدود", tone: "warning", action: "فعال کردن" },
] as const;

export default async function AdminSettingsPage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}) {
  if ((await readAdminPanelAccess()).mode !== "admin") return <p role="alert">دسترسی تأیید نشد.</p>;
  const previewMode = isAdminPreviewMode();
  const unavailable = "—";
  const health = previewMode ? null : await readSettingsHealth();
  const general=previewMode?null:await readGeneralSettings();
  if(general) return <LiveGeneral general={general} health={health} result={(await searchParams).result}/>;
  const checkedAt = health ? new Date(health.checkedAtUtc).toLocaleString("fa-IR", {timeZone:"Asia/Tehran"}) : unavailable;
  const checks = health ? [health.postgres, health.rabbitmq].filter(status => status !== "Disabled") : [];
  const liveMetrics = health ? [environmentName(health.environment), checks.length && checks.every(x => x === "Healthy") ? "آماده‌به‌کار" : checks.some(x => x === "Unhealthy" || x === "Degraded") ? "نیازمند بررسی" : "نامشخص", unavailable, checks.length && checks.every(x => ["Healthy","Degraded","Unhealthy"].includes(x)) ? checks.filter(x => x !== "Healthy").length.toLocaleString("fa-IR") : unavailable] : null;
  return (
    <section className="admin-settings admin-settings--general" data-node-id="721:12" data-name="Admin / Settings">
      <header className="admin-settings__header"><h1>تنظیمات عمومی</h1><p>اطلاعات پایه پلتفرم، سلامت سرویس‌ها، دسترسی سراسری و حالت نگهداری چارخونه</p></header>
      <SettingsTabs activePath="/admin/settings" />
      <p className="admin-settings__availability" role="note">{previewMode ? "پیش‌نمایش طراحی؛ همه وضعیت‌ها و اطلاعات زیر نمونه‌اند و هیچ تغییری ثبت نمی‌شود." : "وضعیت آخرین بررسی خدمات. امکان ویرایش تنظیمات عمومی فعلاً در دسترس نیست."}</p>
      <section className="admin-settings__metrics" aria-label="وضعیت عمومی">
        {previewMetrics.map((item,index) => <article key={item.label}><span>{item.label}</span><strong>{previewMode ? item.value : liveMetrics?.[index] ?? unavailable}</strong><small>{previewMode ? item.note : health && index !== 2 ? (index === 0 ? "محیط کاری" : "آخرین بررسی") : "در دسترس نیست"}</small></article>)}
      </section>
      <section className="admin-settings__panel">
        <div className="admin-settings__panel-heading"><h2>اطلاعات پلتفرم و پشتیبانی</h2><p>اطلاعات پایه برای کانال‌های عمومی، پشتیبانی و پیام‌های سیستمی</p></div>
        <div className="admin-settings__fields admin-settings__fields--four">
          <label><span>نام پلتفرم</span><input disabled defaultValue="چارخونه" /></label>
          <label><span>ایمیل پشتیبانی</span><input disabled dir="ltr" defaultValue={previewMode ? "support@charkhooneh.ir" : ""} placeholder="در دسترس نیست" /></label>
          <label><span>شماره پشتیبانی</span><input disabled defaultValue={previewMode ? "۰۲۱-۹۱۰۰۰۰۰۰" : ""} placeholder="در دسترس نیست" /></label>
          <label><span>منطقه زمانی</span><input disabled defaultValue={previewMode ? "تهران (UTC+03:30)" : ""} placeholder="در دسترس نیست" /></label>
        </div>
        <button className="admin-settings__primary" type="button" disabled>ذخیره اطلاعات</button>
      </section>
      <section className="admin-settings__panel">
        <div className="admin-settings__panel-heading"><h2>کنترل سرویس‌های اصلی</h2><p>مشاهده وضعیت سرویس‌ها و مدیریت دسترسی</p></div>
        <div className="admin-settings__service-table" role="table" aria-label="سرویس‌های اصلی">
          <div className="admin-settings__service-row admin-settings__service-row--head" role="row"><span role="columnheader">اقدام</span><span role="columnheader">وضعیت</span><span role="columnheader">آخرین بررسی</span><span role="columnheader">سرویس</span></div>
          {services.map(item => <div className="admin-settings__service-row" role="row" key={item.name}>
            <span role="cell"><button type="button" disabled className="admin-settings__secondary admin-settings__secondary--small">{previewMode ? item.action : "تغییر وضعیت"}</button></span>
            <span role="cell"><b className={`admin-settings__badge admin-settings__badge--${previewMode ? item.tone : "neutral"}`}>{previewMode ? item.status : "نامشخص"}</b></span>
            <span role="cell">{previewMode ? item.time : unavailable}</span><strong role="cell">{item.name}</strong>
          </div>)}
        </div>
      </section>
      {!previewMode && <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>آزمایش اتصال زیرساخت</h2><p>{health ? `آخرین بررسی: ${checkedAt}` : "نتیجه بررسی دریافت نشد؛ اتصال یا دسترسی را بررسی کنید."}</p></div><div className="admin-settings__mini-grid"><article><span>API</span><strong>{health ? "پاسخ دریافت شد" : "نامشخص"}</strong></article><article><span>پایگاه داده</span><strong>{settingsHealthLabel(health?.postgres)}</strong></article><article><span>صف پیام</span><strong>{settingsHealthLabel(health?.rabbitmq)}</strong></article></div><form action="/admin/settings" method="get"><button className="admin-settings__primary" type="submit">بررسی دوباره اتصال</button></form></section>}
      <div className="admin-settings__split">
        <section className="admin-settings__panel">
          <div className="admin-settings__panel-heading"><h2>حالت نگهداری و پیام سراسری</h2><p>وضعیت نگهداری برنامه‌ریزی‌شده و پیام عمومی کاربران</p></div>
          <div className="admin-settings__mini-grid"><article><span>وضعیت فعلی</span><strong>{previewMode ? "غیرفعال" : unavailable}</strong></article><article><span>بازه برنامه‌ریزی‌شده</span><strong>{previewMode ? "تعریف نشده" : unavailable}</strong></article><article><span>پیام کاربران</span><strong>{previewMode ? "سامانه در دسترس است" : unavailable}</strong></article></div>
        </section>
        <section className="admin-settings__panel">
          <div className="admin-settings__panel-heading"><h2>کنترل دسترسی سراسری</h2><p>وضعیت امکان ثبت‌نام، ایجاد پرونده و پرداخت جدید</p></div>
          <div className="admin-settings__mini-grid">{["ثبت‌نام جدید", "ایجاد پرونده", "پرداخت جدید"].map(label => <article key={label}><span>{label}</span><strong className={previewMode ? "admin-settings__ok" : undefined}>{previewMode ? "مجاز" : unavailable}</strong></article>)}</div>
          <button className="admin-settings__primary" type="button" disabled>ذخیره دسترسی‌ها</button>
        </section>
      </div>
      <p className="admin-settings__audit">{previewMode ? "آخرین تغییر نمونه: امروز ۱۳:۵۵" : "سابقه تغییر تنظیمات عمومی در دسترس نیست."}</p>
    </section>
  );
}

function LiveGeneral({general,health,result}:{general:SettingsSnapshot<GeneralSettings>;health:SettingsHealth|null;result:unknown}){
  const g=general.value;
  return <section className="admin-settings admin-settings--general" dir="rtl"><header className="admin-settings__header"><h1>تنظیمات عمومی</h1><p>اطلاعات پایه، سلامت و پذیرش درخواست‌های جدید</p></header><SettingsTabs activePath="/admin/settings"/>
    {result==="saved"?<p role="status">تنظیمات ثبت شد.</p>:result==="error"?<p role="alert">ثبت تأیید نشد؛ اطلاعات را دوباره بررسی کنید.</p>:null}
    <section className="admin-settings__metrics"><article><span>محیط اجرا</span><strong>{environmentName(health?.environment)}</strong></article><article><span>پایگاه داده</span><strong>{settingsHealthLabel(health?.postgres)}</strong></article><article><span>صف پیام</span><strong>{settingsHealthLabel(health?.rabbitmq)}</strong></article><article><span>نگهداری پذیرش</span><strong>{g.maintenance?"فعال":"غیرفعال"}</strong></article></section>
    <form method="post" action="/admin/api/settings"><input type="hidden" name="action" value="general"/><input type="hidden" name="revision" value={general.revision}/>
      <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>اطلاعات پلتفرم و پشتیبانی</h2></div><div className="admin-settings__fields admin-settings__fields--four">
      <label><span>نام پلتفرم</span><input name="name" required maxLength={120} defaultValue={g.name}/></label>
      <label><span>ایمیل پشتیبانی</span><input name="supportEmail" required type="email" dir="ltr" maxLength={160} defaultValue={g.supportEmail}/></label>
      <label><span>شماره پشتیبانی (بین‌المللی)</span><input name="supportPhone" required dir="ltr" maxLength={16} defaultValue={g.supportPhone}/></label>
      <label><span>منطقه زمانی مالی</span><input disabled value="تهران" readOnly/></label></div></section>
      <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>کنترل پذیرش و پیام نگهداری</h2><p>فقط ثبت‌نام و ایجاد پرونده جدید محدود می‌شوند؛ ورود مدیر، تکمیل ثبت‌نام رزروشده و تسویه‌های جاری برقرار می‌مانند.</p></div><div className="admin-settings__fields">
      <label><span>ایجاد پرونده جدید</span><select name="acceptNewCases" defaultValue={String(g.acceptNewCases)}><option value="true">مجاز</option><option value="false">متوقف</option></select></label>
      <label><span>ثبت‌نام جدید</span><select name="acceptNewRegistration" defaultValue={String(g.acceptNewRegistration)}><option value="true">مجاز</option><option value="false">متوقف</option></select></label>
      <label><span>نگهداری پذیرش</span><select name="maintenance" defaultValue={String(g.maintenance)}><option value="false">غیرفعال</option><option value="true">فعال</option></select></label>
      <label><span>پیام عمومی نگهداری</span><input name="maintenanceMessage" maxLength={500} defaultValue={g.maintenanceMessage}/></label></div><button type="submit" className="admin-settings__primary">ذخیره اطلاعات و دسترسی‌ها</button></section>
    </form>
    <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>بررسی سلامت زیرساخت</h2><p>{health?new Date(health.checkedAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran"}):"نتیجه دریافت نشد."}</p></div><form method="get" action="/admin/settings"><button type="submit" className="admin-settings__primary">بررسی دوباره اتصال</button></form></section>
  </section>;
}
