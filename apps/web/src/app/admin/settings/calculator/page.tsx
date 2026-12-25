import Link from "next/link";
import SettingsTabs from "../SettingsTabs";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { testSettingsCalculator, readCalculatorPolicy } from "@/lib/adminSettings";
import { dashboardRial } from "@/lib/adminDashboardValues";

const metrics = [
  { label: "نسخه فعال", value: "۱۴۰۵.۲", note: "منتشرشده برای کاربران" },
  { label: "قواعد فعال", value: "۴", note: "متصل به طرح‌های مالی" },
  { label: "تغییرات پیش‌نویس", value: "۳ تغییر", note: "هنوز منتشر نشده" },
  { label: "آخرین انتشار", value: "امروز ۱۰:۳۰", note: "بدون خطای گزارش‌شده" },
] as const;
const rules = [
  { id: "CAL-1405-02", linkId: "CAL-1405-02", connection: "طرح ودیعه", version: "۱۴۰۵.۲", status: "فعال", tone: "success" },
  { id: "CAL-1405-01", linkId: "CAL-1405-01", connection: "اجاره سازمانی", version: "۱۴۰۵.۱", status: "فعال", tone: "success" },
  { id: "CAL-1405-03", linkId: "CAL-1405-03", connection: "تأمین مالی آتیه", version: "۱۴۰۵.۱", status: "فعال", tone: "success" },
  { id: "CAL-1405-04", linkId: "CAL-1405-04", connection: "طرح آزمایشی", version: "پیش‌نویس", status: "پیش‌نویس", tone: "warning" },
] as const;


export default async function AdminCalculatorPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  if (!isAdminPreviewMode()) return <LiveCalculator query={await searchParams}/>;
  return (
    <section className="admin-settings admin-calculator" data-node-id="732:12" data-name="Admin / Settings / Calculator">
      <header className="admin-settings__header"><h1>تنظیمات</h1><p>مدیریت قواعد، تنظیمات و انتشار ماشین‌حساب</p></header>
      <SettingsTabs activePath="/admin/settings/calculator" />
    <p className="admin-settings__availability" role="note">پیش‌نمایش طراحی؛ مقادیر، وضعیت‌ها و رویدادهای این بخش نمونه‌اند و تنظیمات واقعی سامانه را نشان نمی‌دهند.</p>
      <section className="admin-settings__metrics">{metrics.map((item) => <article key={item.label}><span>{item.label}</span><strong>{item.value}</strong><small>{item.note}</small></article>)}</section>

      <div className="admin-calculator__columns">
        <section className="admin-settings__panel admin-calculator__rules">
          <div className="admin-settings__panel-heading"><h2>قواعد ماشین‌حساب</h2><p>هر قاعده می‌تواند به یک یا چند طرح مالی متصل شود و مستقل نسخه‌بندی شود.</p></div>
          <div className="admin-calculator__rule-table" role="table">
            <div className="admin-calculator__rule-row admin-calculator__rule-row--head" role="row"><span>اقدام</span><span>وضعیت</span><span>نسخه</span><span>اتصال</span><span>قاعده</span></div>
            {rules.map((rule) => <div className="admin-calculator__rule-row" role="row" key={rule.id}><span><Link className="admin-settings__secondary admin-calculator__manage" href={`/admin/settings/calculator/rules/${rule.linkId}`}>مدیریت</Link></span><span><b className={`admin-settings__badge admin-settings__badge--${rule.tone}`}>{rule.status}</b></span><span>{rule.version}</span><span>{rule.connection}</span><strong>{rule.id}</strong></div>)}
          </div>
          <div className="admin-calculator__rule-footer"><button className="admin-settings__primary" type="button" disabled>قاعده جدید</button><p>۴ قاعده فعال از ۵ قاعده ثبت‌شده</p></div>
        </section>

        <section className="admin-settings__panel admin-calculator__editor">
          <div className="admin-settings__panel-heading"><h2>تنظیم قاعده منتخب</h2><p>نمونه: CAL-1405-02 — تغییرات قبل از انتشار به‌صورت پیش‌نویس ذخیره می‌شوند.</p></div>
          <div className="admin-calculator__badges"><b className="admin-settings__badge admin-settings__badge--success">فعال</b><b className="admin-settings__badge admin-settings__badge--success">متصل به ۲ طرح</b></div>
          <div className="admin-settings__fields admin-calculator__field-grid">
            <label><span>حداقل مبلغ</span><input disabled defaultValue="۵۰ میلیون تومان" /></label><label><span>حداکثر مبلغ</span><input disabled defaultValue="۵۰۰ میلیون تومان" /></label>
            <label><span>کارمزد پیش‌فرض</span><input disabled defaultValue="۱٫۵٪" /></label><label><span>نرخ تبدیل رهن / اجاره</span><input disabled defaultValue="مقدار قراردادی قاعده" readOnly /></label>
            <label><span>گرد کردن مبلغ</span><input disabled defaultValue="نزدیک‌ترین ۱۰٬۰۰۰ تومان" /></label><label><span>مدت اعتبار نتیجه</span><input disabled defaultValue="۲۴ ساعت" /></label>
          </div>
          <div className="admin-calculator__actions"><button className="admin-settings__secondary" type="button" disabled>ذخیره پیش‌نویس</button><button className="admin-settings__primary" type="button" disabled>ذخیره و انتشار</button><button className="admin-calculator__warning" type="button" disabled>غیرفعال کردن</button></div>
        </section>
      </div>

      <section className="admin-settings__panel admin-calculator__test"><div className="admin-settings__panel-heading"><h2>آزمون قاعده قبل از انتشار</h2><p>ورودی نمونه را اجرا کنید تا اعتبار محدودیت‌ها و خروجی قاعده قبل از انتشار بررسی شود.</p></div><div className="admin-calculator__test-grid"><label><span>قاعده مورد آزمون</span><input disabled defaultValue="CAL-1405-02" /></label><label><span>ودیعه نمونه</span><input disabled defaultValue="۴۰۰ میلیون تومان" /></label><label><span>اجاره نمونه</span><input disabled defaultValue="۸ میلیون تومان" /></label><article><span>نتیجه تست</span><strong>موفق — ورودی در محدوده قاعده</strong></article><button className="admin-settings__primary" type="button" disabled>اجرای تست</button></div></section>

      <section className="admin-settings__panel admin-calculator__versions"><div className="admin-settings__panel-heading"><h2>نسخه‌بندی و انتشار</h2><p>هر انتشار نسخه جدید می‌سازد و نسخه قبلی برای بازگشت اضطراری حفظ می‌شود.</p></div><div className="admin-calculator__version-grid"><article><strong>۱۴۰۵.۲</strong><b className="admin-settings__badge admin-settings__badge--success">فعال</b><span>امروز ۱۰:۳۰</span></article><article><strong>۱۴۰۵.۳</strong><b className="admin-settings__badge admin-settings__badge--warning">پیش‌نویس</b><span>۳ تغییر</span></article><button className="admin-settings__secondary" type="button" disabled>بازگشت به نسخه قبل</button><button className="admin-settings__primary" type="button" disabled>انتشار نسخه جدید</button></div></section>
    </section>
  );
}

function normalizeRial(value: string | string[] | undefined) {
  return typeof value === "string" ? value.replace(/[۰-۹]/g, c => String("۰۱۲۳۴۵۶۷۸۹".indexOf(c))).replace(/[٠-٩]/g, c => String("٠١٢٣٤٥٦٧٨٩".indexOf(c))) : "";
}
async function LiveCalculator({query}: {query: Record<string,string|string[]|undefined>}) {
  const policy=await readCalculatorPolicy();
  const submitted = query.cash !== undefined || query.rent !== undefined;
  const cash = normalizeRial(query.cash), rent = normalizeRial(query.rent);
  const result = submitted ? await testSettingsCalculator(cash,rent) : null;
  return <section className="admin-settings admin-calculator" dir="rtl">
    <header className="admin-settings__header"><h1>تنظیمات ماشین‌حساب</h1><p>آزمون محاسبه سمت سرور و مدیریت قواعد</p></header>
    <SettingsTabs activePath="/admin/settings/calculator"/>
    <section className="admin-settings__panel admin-calculator__test">
      <div className="admin-settings__panel-heading"><h2>آزمون محاسبه تبدیل به رهن کامل</h2><p>فقط محاسبه واقعی دامنه انجام می‌شود؛ بدون ایجاد پرونده، پرداخت یا تغییر قاعده. مبالغ به ریال وارد شوند.</p></div>
      <form method="get" action="/admin/settings/calculator" className="admin-calculator__test-grid">
        <label><span>ودیعه نمونه (ریال)</span><input name="cash" inputMode="numeric" required maxLength={16} defaultValue={cash.slice(0,16)}/></label>
        <label><span>اجاره ماهانه نمونه (ریال)</span><input name="rent" inputMode="numeric" required maxLength={16} defaultValue={rent.slice(0,16)}/></label>
        <article aria-live="polite"><span>نتیجه محاسبه رهن کامل</span><strong>{result ? dashboardRial(result.fullDepositRial) : submitted ? "محاسبه تأیید نشد؛ ورودی یا اتصال را بررسی کنید." : "هنوز آزمون اجرا نشده است"}</strong></article>
        <button type="submit" className="admin-settings__primary">اجرای تست</button>
      </form>
    </section>
    <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>محدوده و ضریب تبدیل</h2><p>مبالغ به ریال و ضریب به صورت اعشاری (۰٫۰۳ یعنی ۳ درصد). این تنظیمات برای آزمون مدیریتی و برآوردهای عمومی و مشتری در زمان فعال بودن تنظیمات پلتفرم استفاده می‌شوند؛ قراردادهای موجود و تأیید وام بانک تغییر نمی‌کنند.</p></div>
      {query.result==="saved"?<p role="status">تنظیمات ذخیره شد.</p>:query.result==="error"?<p role="alert">ذخیره تأیید نشد.</p>:null}
      {policy?<form method="post" action="/admin/api/settings"><input type="hidden" name="action" value="calculator"/><input type="hidden" name="revision" value={policy.revision}/><div className="admin-settings__fields">
        <label><span>حداقل ودیعه (ریال)</span><input name="minDepositRial" type="number" min={0} max={1e15} required defaultValue={policy.value.minDepositRial}/></label>
        <label><span>حداکثر ودیعه (ریال)</span><input name="maxDepositRial" type="number" min={0} max={1e15} required defaultValue={policy.value.maxDepositRial}/></label>
        <label><span>حداقل اجاره (ریال)</span><input name="minRentRial" type="number" min={0} max={1e15} required defaultValue={policy.value.minRentRial}/></label>
        <label><span>حداکثر اجاره (ریال)</span><input name="maxRentRial" type="number" min={0} max={1e15} required defaultValue={policy.value.maxRentRial}/></label>
        <label><span>ضریب تبدیل</span><input name="conversionRatio" type="number" min={0.000001} max={1} step={0.000001} required defaultValue={policy.value.conversionRatio}/></label>
        </div><button className="admin-settings__primary" type="submit">ذخیره تنظیمات</button></form>:<p role="alert">تنظیمات در دسترس نیست.</p>}
    </section>
  </section>;
}
