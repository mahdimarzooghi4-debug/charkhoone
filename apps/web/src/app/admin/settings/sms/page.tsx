import {readSmsConfiguration} from "@/lib/adminSettings";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import UnavailableSettings from "../UnavailableSettings";
import Link from "next/link";
import SettingsTabs from "../SettingsTabs";

const metrics = [
  { label: "وضعیت سرویس", value: "متصل", note: "آخرین بررسی: ۲ دقیقه پیش" }, { label: "نرخ تحویل امروز", value: "۹۸٫۷٪", note: "۱٬۲۴۶ پیام تحویل‌شده" }, { label: "صف ارسال", value: "۱۲ پیام", note: "در انتظار ارسال" }, { label: "خطاهای امروز", value: "۴ مورد", note: "نیازمند بررسی", danger: true },
] as const;
const templates = [
  { id: "otp-login", name: "رمز یک‌بارمصرف ورود", use: "ورود و احراز هویت", sent: "امروز ۱۴:۳۲" }, { id: "case-status", name: "وضعیت پرونده", use: "تغییر مرحله / نیازمند اقدام", sent: "امروز ۱۳:۱۰" }, { id: "payment", name: "پرداخت", use: "موفق / ناموفق / در انتظار", sent: "دیروز ۱۸:۰۵" }, { id: "settlement", name: "تسویه", use: "ثبت یا تکمیل تسویه", sent: "۲ روز پیش" },
] as const;

export default async function AdminSmsSettingsPage() {
  if (!isAdminPreviewMode()) return <LiveSms/>;

  return <section className="admin-settings admin-sms" data-node-id="732:166" data-name="Admin / Settings / SMS">
    <header className="admin-settings__header"><h1>تنظیمات</h1><p>مدیریت اتصال سامانه پیامکی، قالب‌ها، سلامت ارسال و پیامک‌های آزمایشی</p></header>
    <SettingsTabs activePath="/admin/settings/sms" />
    <p className="admin-settings__availability" role="note">پیش‌نمایش طراحی؛ مقادیر، وضعیت‌ها و رویدادهای این بخش نمونه‌اند و تنظیمات واقعی سامانه را نشان نمی‌دهند.</p>
    <section className="admin-settings__metrics">{metrics.map((item) => <article key={item.label}><span>{item.label}</span><strong className={"danger" in item && item.danger ? "admin-sms__danger" : ""}>{item.value}</strong><small>{item.note}</small></article>)}</section>

    <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>اتصال و تنظیمات سامانه پیامکی</h2><p>ارائه‌دهنده، خط ارسال و اطلاعات دسترسی را مدیریت کنید. کلید API فقط به‌صورت ماسک‌شده نمایش داده می‌شود.</p></div><div className="admin-settings__fields admin-sms__provider-grid"><label><span>ارائه‌دهنده</span><input disabled defaultValue="کاوه‌نگار" /></label><label><span>شماره / خط ارسال</span><input disabled dir="ltr" defaultValue="1000XXXX" /></label><label><span>API Key</span><input disabled dir="ltr" defaultValue="••••••••••••••••" readOnly /></label><label><span>محیط ارسال</span><input disabled dir="ltr" defaultValue="Production" /></label></div><div className="admin-sms__connection-row"><b className="admin-settings__badge admin-settings__badge--success">اتصال سالم</b><span>آخرین تست اتصال: امروز ۱۴:۲۲ • زمان پاسخ: ۲۱۰ms</span><button className="admin-settings__secondary" type="button" disabled>تست اتصال</button><button className="admin-settings__primary" type="button" disabled>ذخیره اتصال</button></div></section>

    <div className="admin-sms__columns"><section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>قالب‌های پیامک</h2><p>قالب‌ها، وضعیت و آخرین ارسال را بدون تغییر کد کنترل کنید.</p></div><div className="admin-sms__table"><div className="admin-sms__row admin-sms__row--head"><span>اقدام</span><span>وضعیت</span><span>آخرین ارسال</span><span>کاربرد</span><span>قالب</span></div>{templates.map((item) => <div className="admin-sms__row" key={item.id}><span><Link className="admin-settings__secondary admin-sms__edit" href={`/admin/settings/sms/templates/${item.id}`}>ویرایش</Link></span><span><b className="admin-settings__badge admin-settings__badge--success">فعال</b></span><span>{item.sent}</span><span>{item.use}</span><strong>{item.name}</strong></div>)}</div></section>
      <section className="admin-settings__panel admin-sms__editor"><div className="admin-settings__panel-heading"><h2>ویرایش قالب منتخب</h2><p>نمونه: رمز یک‌بارمصرف ورود</p></div><div className="admin-settings__fields"><div className="admin-sms__two"><label><span>کد قالب</span><input disabled dir="ltr" defaultValue="OTP_LOGIN" /></label><label><span>وضعیت</span><input disabled defaultValue="فعال" /></label></div><label><span>متن پیام</span><textarea disabled defaultValue={"کد ورود شما به چارخونه: {{code}}\nاین کد تا {{ttl}} دقیقه معتبر است."} /></label></div><div className="admin-sms__actions"><button className="admin-settings__secondary" type="button" disabled>ذخیره پیش‌نویس</button><button className="admin-settings__primary" type="button" disabled>ذخیره و فعال‌سازی</button></div></section></div>

    <section className="admin-settings__panel admin-sms__test"><div className="admin-settings__panel-heading"><h2>ارسال پیامک آزمایشی</h2><p>قبل از فعال‌سازی قالب یا تغییر ارائه‌دهنده، پیام آزمایشی ارسال و نتیجه تحویل را بررسی کنید.</p></div><div className="admin-sms__test-grid"><label><span>شماره مقصد آزمایشی</span><input disabled defaultValue="۰۹۱۲•••••۶۷" /></label><label><span>قالب</span><input disabled defaultValue="رمز یک‌بارمصرف ورود" /></label><label><span>متغیرهای نمونه</span><input disabled dir="ltr" defaultValue="code=482931 / ttl=2" /></label><button className="admin-settings__primary" type="button" disabled>ارسال آزمایشی</button></div><div className="admin-sms__test-result"><b className="admin-settings__badge admin-settings__badge--success">آخرین تست: تحویل‌شده</b><span>شناسه ارسال TEST-SMS-1405-231 • تحویل در ۳٫۲ ثانیه</span></div></section>
  </section>;
}

async function LiveSms(){
 const sms=await readSmsConfiguration();if(!sms)return <UnavailableSettings path="/admin/settings/sms"/>;
 return <section className="admin-settings admin-sms" dir="rtl"><header className="admin-settings__header"><h1>سامانه پیامکی</h1></header><SettingsTabs activePath="/admin/settings/sms"/>
 <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>پیکربندی واقعی پیامک</h2><p>وجود پیکربندی به معنی تحویل موفق پیامک نیست.</p></div><div className="admin-settings__mini-grid"><article><span>ارائه‌دهنده</span><strong>{sms.configured?"SMS.ir":"در دسترس نیست"}</strong></article><article><span>شناسه قالب OTP</span><strong>{sms.templateId?.toLocaleString("fa-IR")??"نامشخص"}</strong></article><article><span>جریان ثبت‌نام</span><strong>{sms.registrationEnabled?"پیکربندی فعال":"غیرفعال"}</strong></article></div><form action="/admin/settings/sms" method="get"><button className="admin-settings__primary" type="submit">بررسی دوباره پیکربندی</button></form></section>
 <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>آزمون ارسال با جریان امن OTP</h2><p>آزمون واقعی از همان ورود مستقل با موبایل انجام می‌شود؛ ادمین نمی‌تواند به شماره دلخواه پیامک خام بفرستد یا کلید محرمانه را از مرورگر تغییر دهد.</p></div><a className="admin-settings__primary" href="/login" target="_blank" rel="noopener noreferrer">باز کردن مسیر ورود و آزمون OTP</a></section></section>;
}
