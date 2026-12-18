import {readWebsiteSettings,type WebsiteSettings} from "@/lib/adminSettings";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import UnavailableSettings from "../UnavailableSettings";
import Link from "next/link";
import SettingsTabs from "../SettingsTabs";

const metrics = [
  { label: "نسخه منتشرشده", value: "۱۴۰۵.۱۸", note: "آخرین انتشار امروز ۱۱:۱۵" },
  { label: "تغییرات پیش‌نویس", value: "۶ مورد", note: "منتظر انتشار روی سایت" },
  { label: "بخش‌های فعال", value: "۷ از ۷", note: "همه بخش‌های صفحه اصلی فعال" },
  { label: "وضعیت سایت", value: "آنلاین", note: "بدون خطای انتشار" },
] as const;
const sections = [
  { id: "hero", name: "بخش آغازین", changed: "امروز ۱۰:۴۲" }, { id: "audiences", name: "مخاطبان", changed: "دیروز" }, { id: "how-it-works", name: "نحوه کار", changed: "۲ روز پیش" }, { id: "why-charkhoone", name: "چرا چارخونه", changed: "۴ روز پیش" }, { id: "download", name: "دانلود اپ", changed: "امروز ۰۹:۱۰" }, { id: "final-cta", name: "دعوت به اقدام نهایی", changed: "۵ روز پیش" }, { id: "footer", name: "پاورقی", changed: "هفته قبل" },
] as const;

export default async function AdminWebsiteSettingsPage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}) {
  if (!isAdminPreviewMode()) return <LiveWebsite result={(await searchParams).result}/>;

  return (
    <section className="admin-settings admin-website" data-node-id="732:89" data-name="Admin / Settings / Website">
      <header className="admin-settings__header"><h1>تنظیمات</h1><p>مدیریت محتوای صفحه اصلی، لینک‌های دانلود، صفحات حقوقی، پیش‌نویس و انتشار نسخه سایت</p></header>
      <SettingsTabs activePath="/admin/settings/website" />
    <p className="admin-settings__availability" role="note">پیش‌نمایش طراحی؛ مقادیر، وضعیت‌ها و رویدادهای این بخش نمونه‌اند و تنظیمات واقعی سامانه را نشان نمی‌دهند.</p>
      <section className="admin-settings__metrics">{metrics.map((item) => <article key={item.label}><span>{item.label}</span><strong>{item.value}</strong><small>{item.note}</small></article>)}</section>

      <div className="admin-website__columns">
        <section className="admin-settings__panel admin-website__sections"><div className="admin-settings__panel-heading"><h2>مدیریت بخش‌های صفحه اصلی</h2><p>بخش‌ها را فعال/غیرفعال کنید و محتوای هر بخش را از همین صفحه ویرایش کنید.</p></div><div className="admin-website__table" role="table"><div className="admin-website__row admin-website__row--head"><span>اقدام</span><span>وضعیت</span><span>آخرین تغییر</span><span>بخش</span></div>{sections.map((item) => <div className="admin-website__row" key={item.id}><span><Link className="admin-settings__secondary admin-website__edit" href={`/admin/settings/website/sections/${item.id}`}>ویرایش</Link></span><span><b className="admin-settings__badge admin-settings__badge--success">فعال</b></span><span>{item.changed}</span><strong>{item.name}</strong></div>)}</div></section>
        <section className="admin-settings__panel admin-website__editor"><div className="admin-settings__panel-heading"><h2>ویرایش بخش منتخب</h2><p>نمونه: بخش آغازین صفحه اصلی</p></div><div className="admin-settings__fields"><label><span>عنوان</span><input disabled defaultValue="راه ساده‌تر برای مدیریت اجاره و تأمین مالی مسکن" /></label><label><span>زیرعنوان</span><input disabled defaultValue="متن معرفی کوتاه و ارزش پیشنهادی چارخونه" /></label><div className="admin-website__pair"><label><span>دکمه اقدام اصلی</span><input disabled defaultValue="شروع با چارخونه" /></label><label><span>وضعیت انتشار</span><input disabled defaultValue="فعال" /></label></div></div><div className="admin-website__actions"><button className="admin-settings__secondary" type="button" disabled>ذخیره پیش‌نویس</button><button className="admin-settings__primary" type="button" disabled>ذخیره و انتشار</button></div></section>
      </div>

      <div className="admin-settings__split">
        <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>دانلود اپ و لینک‌ها</h2><p>لینک‌های دانلود و وضعیت انتشار نسخه‌ها را کنترل کنید.</p></div><div className="admin-settings__fields admin-website__two"><label><span>Android</span><input disabled defaultValue="لینک دانلود فعال" /></label><label><span>iOS</span><input disabled defaultValue="به‌زودی" /></label></div><button className="admin-settings__secondary" type="button" disabled>ذخیره لینک‌ها</button></section>
        <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>پاورقی، تماس و صفحات حقوقی</h2><p>اطلاعات تماس، قوانین، حریم خصوصی و لینک شرکا.</p></div><div className="admin-settings__fields admin-website__two"><label><span>اطلاعات تماس</span><input disabled defaultValue="۰۲۱-۹۱۰۰۰۰۰۰ / support@..." /></label><label><span>قوانین و حریم خصوصی</span><input disabled defaultValue="منتشرشده" /></label></div></section>
      </div>

      <section className="admin-settings__panel admin-website__publish"><div className="admin-settings__panel-heading"><h2>انتشار سایت</h2><p>تغییرات ابتدا به‌صورت پیش‌نویس ذخیره می‌شوند و فقط با انتشار ادمین روی سایت اصلی اعمال خواهند شد.</p></div><div className="admin-website__publish-row"><b className="admin-settings__badge admin-settings__badge--success">نسخه ۱۴۰۵.۱۸</b><b className="admin-settings__badge admin-settings__badge--warning">۶ تغییر منتشرنشده</b><span>آخرین انتشار: امروز ۱۱:۱۵</span><button className="admin-settings__primary" type="button" disabled>انتشار تغییرات سایت</button></div><small>انتشار، نسخه جدید سایت را ثبت می‌کند و امکان برگشت به نسخه قبل باید در پیاده‌سازی حفظ شود.</small></section>
    </section>
  );
}

const editableFields:[keyof WebsiteSettings,string][]=[["heroTitle","عنوان اصلی"],["heroBody","متن معرفی"],["audienceTitle","عنوان مخاطبان"],["processTitle","عنوان مراحل"],["benefitsTitle","عنوان مزایا"],["ctaTitle","عنوان دعوت به اقدام"],["address","نشانی پاورقی"]];
async function LiveWebsite({result}:{result:unknown}){
  const settings=await readWebsiteSettings();if(!settings)return <UnavailableSettings path="/admin/settings/website"/>;
  return <section className="admin-settings admin-website" dir="rtl"><header className="admin-settings__header"><h1>مدیریت سایت</h1></header><SettingsTabs activePath="/admin/settings/website"/>
    {result==="saved"?<p role="status">عملیات ثبت شد.</p>:result==="error"?<p role="alert">عملیات تأیید نشد؛ نسخه را دوباره بررسی کنید.</p>:null}
    <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>پیش‌نویس محتوای سایت</h2><p>ذخیره پیش‌نویس سایت عمومی را تغییر نمی‌دهد.</p></div><form method="post" action="/admin/api/settings"><input type="hidden" name="action" value="website"/><input type="hidden" name="revision" value={settings.draft.revision}/><div className="admin-settings__fields">{editableFields.map(([key,label])=><label key={key}><span>{label}</span><input name={key} maxLength={key==="heroBody"?600:key==="address"?400:120} required defaultValue={settings.draft.value[key]}/></label>)}</div><button className="admin-settings__primary" type="submit">ذخیره پیش‌نویس</button></form></section>
    <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>انتشار سایت</h2><p>نسخه منتشرشده: {settings.live.revision.toLocaleString("fa-IR")}</p></div><p>{settings.draft.value.heroTitle} — {settings.draft.value.heroBody}</p><form method="post" action="/admin/api/settings"><input type="hidden" name="action" value="publish"/><input type="hidden" name="draftRevision" value={settings.draft.revision}/><input type="hidden" name="liveRevision" value={settings.live.revision}/><button type="submit" className="admin-settings__primary">انتشار پیش‌نویس ذخیره‌شده</button></form><a href="/" className="admin-settings__secondary">مشاهده سایت</a></section>
  </section>;
}
