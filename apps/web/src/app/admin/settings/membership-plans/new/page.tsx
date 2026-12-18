import SettingsTabs from "@/app/admin/settings/SettingsTabs";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import UnavailableSettings from "../../UnavailableSettings";
import Link from "next/link";


const metrics=[{label:"طرح‌های فعال",value:"۳ طرح",note:"قابل انتخاب در مرحله عضویت مستأجر"},{label:"پیش‌نویس",value:"۰ طرح",note:"در حال حاضر پیش‌نویسی وجود ندارد"},{label:"تعداد استفاده",value:"۱ تا ۳ بار",note:"بر اساس تعداد دفعات استفاده"},{label:"نیازمند بازبینی",value:"۰ طرح",note:"همه طرح‌های فعال منتشر شده‌اند"}] as const;
const plans=[{id:"MEM-01",slug:"mem-01",name:"طرح ۱ بار استفاده",uses:"۱ بار",ceiling:"۵۰۰ میلیون",price:"۲٬۵۰۰٬۰۰۰ تومان"},{id:"MEM-02",slug:"mem-02",name:"طرح ۲ بار استفاده",uses:"۲ بار",ceiling:"۷۵۰ میلیون",price:"۴٬۰۰۰٬۰۰۰ تومان"},{id:"MEM-03",slug:"mem-03",name:"طرح ۳ بار استفاده",uses:"۳ بار",ceiling:"۱٬۰۰۰ میلیون",price:"۵٬۵۰۰٬۰۰۰ تومان"}] as const;

export default function AdminMembershipPlanAddPage(){
  if (!isAdminPreviewMode()) return <UnavailableSettings path="/admin/settings/membership-plans" detail/>;
return <section className="admin-settings admin-membership" data-node-id="945:346" data-name="Admin / Settings / Membership Plans / Add">
 <header className="admin-settings__header"><h1>تنظیمات</h1><p>تعریف طرح عضویت جدید، سقف تأمین مالی، تعداد استفاده و مبلغ حق عضویت</p></header>
 <SettingsTabs activePath="/admin/settings/membership-plans" />
 <section className="admin-settings__metrics">{metrics.map(item=><article key={item.label}><span>{item.label}</span><strong>{item.value}</strong><small>{item.note}</small></article>)}</section>
 <div className="admin-membership__title-row"><div><h2>طرح‌های عضویت</h2><p>سقف تأمین مالی، تعداد استفاده و مبلغ حق عضویت هر طرح را مدیریت کنید.</p></div></div>
 <section className="admin-settings__panel admin-membership__table-card"><div className="admin-membership__table"><div className="admin-membership__row admin-membership__row--head"><span>اقدام</span><span>وضعیت</span><span>شناسه</span><span>حق عضویت</span><span>سقف تأمین</span><span>تعداد استفاده</span><span>نام طرح</span></div>{plans.map(plan=><div className="admin-membership__row" key={plan.id}><span><Link className="admin-settings__secondary admin-membership__edit" href={`/admin/settings/membership-plans/${plan.slug}`}>ویرایش</Link></span><span><b className="admin-settings__badge admin-settings__badge--success">فعال</b></span><strong className="admin-membership__id">{plan.id}</strong><span>{plan.price}</span><span>{plan.ceiling}</span><span>{plan.uses}</span><strong>{plan.name}</strong></div>)}</div><p className="admin-membership__count">۳ طرح فعال</p></section>
 <section className="admin-settings__panel admin-membership__form"><div className="admin-membership__form-head"><div><h2>افزودن طرح عضویت</h2><p>طرح عضویت جدید را تعریف کنید؛ تا زمان انتشار در وضعیت پیش‌نویس باقی می‌ماند.</p></div><div><button className="admin-settings__primary" type="button" disabled>ثبت طرح</button><Link className="admin-membership__cancel" href="/admin/settings/membership-plans">انصراف</Link></div></div><div className="admin-membership__field-grid"><article><span>حق عضویت</span><input disabled placeholder="مثلاً ۲٬۵۰۰٬۰۰۰ تومان" /></article><article><span>سقف تأمین مالی</span><input disabled placeholder="مثلاً ۵۰۰٬۰۰۰٬۰۰۰ تومان" /></article><article><span>تعداد استفاده</span><input disabled placeholder="مثلاً ۱ بار" /></article><article><span>نام طرح</span><input disabled placeholder="نام طرح عضویت را وارد کنید" /></article><article><span>وضعیت انتشار</span><strong>پیش‌نویس</strong></article></div></section>
 </section>}
