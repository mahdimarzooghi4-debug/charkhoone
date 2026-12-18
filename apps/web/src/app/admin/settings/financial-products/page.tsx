import Link from "next/link";
import SettingsTabs from "../SettingsTabs";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import { randomUUID } from "node:crypto";
import { readCatalogStatus,readCatalogLenders,readFinancialDraft,readSettingsPlans } from "@/lib/adminSettings";

const metrics = [
  { label: "طرح‌های فعال", value: "۵ طرح", note: "قابل انتخاب در تجربه کاربر" },
  { label: "پیش‌نویس", value: "۲ طرح", note: "هنوز منتشر نشده‌اند" },
  { label: "شرکای ارائه‌دهنده", value: "۴ شریک", note: "بانک، صندوق و سازمان" },
  { label: "نیازمند بازبینی", value: "۱ طرح", note: "شرایط مالی در انتظار تأیید" },
] as const;
const products = [
  { id: "deposit-housing", name: "طرح ودیعه مسکن", partner: "بانک توسعه مسکن", ceiling: "۵۰۰ میلیون", fee: "۱٫۵٪", calculator: "CAL-1405-02", status: "فعال", tone: "success" },
  { id: "corporate-rent", name: "طرح اجاره سازمانی", partner: "سازمان رفاه کارکنان", ceiling: "۳۰۰ میلیون", fee: "توافقی", calculator: "CAL-1405-01", status: "فعال", tone: "success" },
  { id: "atiye-financing", name: "طرح تأمین مالی آتیه", partner: "صندوق مسکن آتیه", ceiling: "۷۰۰ میلیون", fee: "۱٫۲٪", calculator: "CAL-1405-03", status: "فعال", tone: "success" },
  { id: "brokerage-pilot", name: "طرح آزمایشی کارگزاری", partner: "کارگزاری سرمایه ایرانیان", ceiling: "۲۵۰ میلیون", fee: "۱٫۸٪", calculator: "CAL-1405-04", status: "پیش‌نویس", tone: "neutral" },
  { id: "urban-housing", name: "طرح مسکن شهری", partner: "بانک شهر نمونه", ceiling: "۴۰۰ میلیون", fee: "۱٫۴٪", calculator: "CAL-1405-02", status: "نیازمند بررسی", tone: "warning" },
] as const;

export default async function AdminFinancialProductsPage({searchParams}: {searchParams: Promise<Record<string,string|string[]|undefined>>}) {
  if (!isAdminPreviewMode()) return <LiveFinancialProducts query={await searchParams}/>;
  return <section className="admin-settings admin-financial-products" data-node-id="755:12" data-name="Admin / Settings / Financial Products">
    <header className="admin-settings__header"><h1>تنظیمات</h1><p>مدیریت طرح‌ها و محصولات مالی، شرایط هر طرح، شریک ارائه‌دهنده و وضعیت انتشار</p></header>
    <SettingsTabs activePath="/admin/settings/financial-products" />
    <p className="admin-settings__availability" role="note">پیش‌نمایش طراحی؛ مقادیر، وضعیت‌ها و رویدادهای این بخش نمونه‌اند و تنظیمات واقعی سامانه را نشان نمی‌دهند.</p>
    <section className="admin-settings__metrics">{metrics.map((item) => <article key={item.label}><span>{item.label}</span><strong>{item.value}</strong><small>{item.note}</small></article>)}</section>
    <div className="admin-financial-products__title-row"><div><h2>طرح‌ها و محصولات مالی</h2><p>شرایط هر طرح، شریک ارائه‌دهنده، محدودیت‌ها و اتصال به ماشین‌حساب را مدیریت کنید.</p></div><Link className="admin-settings__primary admin-financial-products__add" href="/admin/settings/financial-products/new">افزودن طرح مالی</Link></div>
    <section className="admin-settings__panel admin-financial-products__table-card"><div className="admin-financial-products__table" role="table"><div className="admin-financial-products__row admin-financial-products__row--head"><span>اقدام</span><span>وضعیت</span><span>ماشین‌حساب</span><span>کارمزد</span><span>سقف تأمین</span><span>شریک ارائه‌دهنده</span><span>نام طرح</span></div>{products.map((item) => <div className="admin-financial-products__row" key={item.id}><span><Link className="admin-settings__secondary admin-financial-products__manage" href={`/admin/settings/financial-products/${item.id}`}>مدیریت</Link></span><span><b className={`admin-settings__badge admin-settings__badge--${item.tone}`}>{item.status}</b></span><strong className="admin-financial-products__rule">{item.calculator}</strong><span>{item.fee}</span><span>{item.ceiling}</span><span>{item.partner}</span><strong>{item.name}</strong></div>)}</div><p className="admin-financial-products__count">۵ طرح از ۷ طرح ثبت‌شده</p></section>
    <section className="admin-settings__panel admin-financial-products__editor"><div className="admin-financial-products__editor-head"><div><h2>ویرایش طرح مالی منتخب</h2><p>طرح ودیعه مسکن — شرایط مالی و اتصال به ماشین‌حساب را از همین فرم مدیریت کنید.</p></div><div><button className="admin-settings__primary" type="button" disabled>ذخیره و انتشار</button><button className="admin-financial-products__draft" type="button" disabled>ذخیره پیش‌نویس</button></div></div><div className="admin-financial-products__field-grid"><article><span>نام طرح</span><strong>طرح ودیعه مسکن</strong></article><article><span>شریک ارائه‌دهنده</span><strong>بانک توسعه مسکن</strong></article><article><span>قاعده ماشین‌حساب</span><strong>CAL-1405-02</strong></article><article><span>وضعیت انتشار</span><strong>فعال</strong></article><article><span>حداقل مبلغ</span><strong>۵۰ میلیون تومان</strong></article><article><span>حداکثر مبلغ</span><strong>۵۰۰ میلیون تومان</strong></article><article><span>مدت</span><strong>۱۲ ماه</strong></article><article><span>کارمزد</span><strong>۱٫۵٪</strong></article></div></section>
  </section>;
}

const statuses: Record<string,string> = {Draft:"پیش‌نویس", Published:"منتشرشده", Suspended:"تعلیق‌شده", Retired:"بازنشسته"};
async function LiveFinancialProducts({query}: {query:Record<string,string|string[]|undefined>}) {
  const candidate = typeof query.page === "string" ? Number(query.page) : 1;
  const page = Number.isSafeInteger(candidate) && candidate >= 1 && candidate <= 10000 ? candidate : 1;
  const [data,capability]=await Promise.all([readSettingsPlans(page),readCatalogStatus()]);
  const enabled=capability?.enabled===true;
  const lenders=enabled?await readCatalogLenders():null;
  const review=typeof query.review==='string'&&enabled?await readFinancialDraft(query.review):null;
  return <section className="admin-settings admin-financial-products" dir="rtl">
    <header className="admin-settings__header"><h1>طرح‌های مالی</h1><p>نسخه‌های واقعی طرح‌های بانکی ثبت‌شده در سامانه</p></header><SettingsTabs activePath="/admin/settings/financial-products"/>
    <p className="admin-settings__availability">طرح بانکی تنها با کلید بانکی ثبت‌شده، سابقه طرح منتشرشده و مرجع تأیید مسئول مالی منتشر می‌شود.</p>
    {query.result==="saved"?<p role="status">عملیات ثبت شد.</p>:query.result==="error"?<p role="alert">عملیات تأیید نشد؛ وضعیت و مرجع تأیید را بررسی کنید.</p>:null}
    <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>طرح‌های مالی</h2></div>
      {!data ? <p role="alert">فهرست در دسترس نیست.</p> : <div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>نام طرح</th><th>نسخه</th><th>دامنه</th><th>مدت (ماه)</th><th>وضعیت ثبت‌شده</th><th>اقدام</th></tr></thead><tbody>
      {data.items.map(item => <tr key={item.planId+"-"+item.version}><td>{item.title}</td><td>{item.version}</td><td>{item.scope === "Public" ? "عمومی" : item.scope === "Organizational" ? "سازمانی" : "نامشخص"}</td><td>{item.termMonths.toLocaleString("fa-IR")}</td><td>{Object.hasOwn(statuses,item.status) ? statuses[item.status] : "نامشخص"}</td><td>{enabled&&item.status==="Draft"&&item.scope==="Public"?<Link href={`/admin/settings/financial-products?page=${page}&review=${item.id}`}>بررسی پیش‌نویس</Link>:null}</td></tr>)}
      {!data.items.length && <tr><td colSpan={6}>طرحی برای نمایش وجود ندارد.</td></tr>}</tbody></table></div>}
      <nav className="admin-users__live-footer"><form method="get" action="/admin/settings/financial-products"><input type="hidden" name="page" value={page}/><button type="submit" className="admin-settings__secondary">بررسی دوباره</button></form>{page>1 && <Link href={`/admin/settings/financial-products?page=${page-1}`}>صفحه قبل</Link>}{data?.hasMore && page<10000 && <Link href={`/admin/settings/financial-products?page=${page+1}`}>صفحه بعد</Link>}</nav>
      {!enabled?<p>مدیریت طرح در این محیط هنوز فعال نشده است.</p>:null}
    </section>
    {enabled&&lenders?.length?<section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>افزودن پیش‌نویس طرح مالی</h2></div><form method="post" action="/admin/api/catalog"><input type="hidden" name="action" value="draft"/><input type="hidden" name="id" value={randomUUID()}/><div className="admin-settings__fields">
    <label><span>بانک دارای سابقه طرح</span><select name="bankDirectoryId" required defaultValue=""><option value="" disabled>انتخاب بانک</option>{lenders.map(bank=><option key={bank.id} value={bank.id}>{bank.name} — {bank.partnerCode.toLocaleString("fa-IR",{useGrouping:false})}</option>)}</select></label>
    <label><span>عنوان طرح</span><input name="title" required maxLength={120}/></label>
    <label><span>شرایط مالی مورد تأیید بانک</span><input name="interestTerms" required maxLength={500}/></label>
    </div><button type="submit" className="admin-settings__primary">ذخیره پیش‌نویس</button></form></section>:enabled?<p>بانک واجد پیش‌شرط ثبت طرح مالی در دسترس نیست.</p>:null}
    {review&&<section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>بررسی و ویرایش پیش‌نویس</h2><p>مدت مصوب: {review.termMonths.toLocaleString("fa-IR")} ماه</p></div>
      <form method="post" action="/admin/api/catalog"><input type="hidden" name="action" value="edit"/><input type="hidden" name="id" value={review.id}/><input type="hidden" name="expectedTitle" value={review.title}/><input type="hidden" name="expectedTerms" value={review.interestTerms}/><div className="admin-settings__fields"><label><span>عنوان</span><input name="title" maxLength={120} required defaultValue={review.title}/></label><label><span>شرایط مالی</span><input name="interestTerms" maxLength={500} required defaultValue={review.interestTerms}/></label></div><button className="admin-settings__secondary" type="submit">ذخیره اصلاحات پیش‌نویس</button></form>
      <form method="post" action="/admin/api/catalog"><input type="hidden" name="action" value="publish"/><input type="hidden" name="id" value={review.id}/><input type="hidden" name="expectedTitle" value={review.title}/><input type="hidden" name="expectedTerms" value={review.interestTerms}/><label><span>مرجع تأیید مسئول مالی</span><input name="approvalReference" maxLength={120} required/></label><button className="admin-settings__primary" type="submit">انتشار نسخه ذخیره‌شده</button></form>
    </section>}
  </section>;
}
