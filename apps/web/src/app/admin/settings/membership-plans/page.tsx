import {randomUUID} from "node:crypto";
import {readMembershipPlans,type MembershipPlan} from "@/lib/adminSettings";
import {dashboardRial} from "@/lib/adminDashboardValues";
import { isAdminPreviewMode } from "@/lib/pilotOperations";
import UnavailableSettings from "../UnavailableSettings";
import Link from "next/link";
import SettingsTabs from "../SettingsTabs";

const metrics = [{label:"طرح‌های فعال",value:"۳ طرح",note:"قابل انتخاب در مرحله عضویت مستأجر"},{label:"پیش‌نویس",value:"۰ طرح",note:"در حال حاضر پیش‌نویسی وجود ندارد"},{label:"تعداد استفاده",value:"۱ تا ۳ بار",note:"بر اساس تعداد دفعات استفاده"},{label:"نیازمند بازبینی",value:"۰ طرح",note:"همه طرح‌های فعال منتشر شده‌اند"}] as const;
const plans = [
  {id:"MEM-01",slug:"mem-01",name:"طرح ۱ بار استفاده",uses:"۱ بار",ceiling:"۵۰۰ میلیون",price:"۲٬۵۰۰٬۰۰۰ تومان"},
  {id:"MEM-02",slug:"mem-02",name:"طرح ۲ بار استفاده",uses:"۲ بار",ceiling:"۷۵۰ میلیون",price:"۴٬۰۰۰٬۰۰۰ تومان"},
  {id:"MEM-03",slug:"mem-03",name:"طرح ۳ بار استفاده",uses:"۳ بار",ceiling:"۱٬۰۰۰ میلیون",price:"۵٬۵۰۰٬۰۰۰ تومان"},
] as const;

export default async function AdminMembershipPlansPage({searchParams}:{searchParams:Promise<Record<string,string|string[]|undefined>>}){
  if (!isAdminPreviewMode()) return <LiveMembership query={await searchParams}/>;
return <section className="admin-settings admin-membership" data-node-id="945:12" data-name="Admin / Settings / Membership Plans">
 <header className="admin-settings__header"><h1>تنظیمات</h1><p>مدیریت طرح‌های عضویت چارخونه، سقف تأمین مالی، تعداد استفاده، مبلغ حق عضویت و وضعیت انتشار</p></header>
 <SettingsTabs activePath="/admin/settings/membership-plans" />
    <p className="admin-settings__availability" role="note">پیش‌نمایش طراحی؛ مقادیر، وضعیت‌ها و رویدادهای این بخش نمونه‌اند و تنظیمات واقعی سامانه را نشان نمی‌دهند.</p>
 <section className="admin-settings__metrics">{metrics.map(item=><article key={item.label}><span>{item.label}</span><strong>{item.value}</strong><small>{item.note}</small></article>)}</section>
 <div className="admin-membership__title-row"><div><h2>طرح‌های عضویت</h2><p>سقف تأمین مالی، تعداد استفاده و مبلغ حق عضویت هر طرح را مدیریت کنید.</p></div><Link className="admin-settings__primary admin-membership__add" href="/admin/settings/membership-plans/new">افزودن طرح عضویت</Link></div>
 <section className="admin-settings__panel admin-membership__table-card"><div className="admin-membership__table"><div className="admin-membership__row admin-membership__row--head"><span>اقدام</span><span>وضعیت</span><span>شناسه</span><span>حق عضویت</span><span>سقف تأمین</span><span>تعداد استفاده</span><span>نام طرح</span></div>{plans.map(plan=><div className="admin-membership__row" key={plan.id}><span><Link className="admin-settings__secondary admin-membership__edit" href={`/admin/settings/membership-plans/${plan.slug}`}>ویرایش</Link></span><span><b className="admin-settings__badge admin-settings__badge--success">فعال</b></span><strong className="admin-membership__id">{plan.id}</strong><span>{plan.price}</span><span>{plan.ceiling}</span><span>{plan.uses}</span><strong>{plan.name}</strong></div>)}</div><p className="admin-membership__count">۳ طرح فعال</p></section>
 </section>}

async function LiveMembership({query}:{query:Record<string,string|string[]|undefined>}){
  const n=typeof query.page==="string"?Number(query.page):1;
  const page=Number.isSafeInteger(n)&&n>=1&&n<=10000?n:1;
  const data=await readMembershipPlans(page);
  if(!data)return <UnavailableSettings path="/admin/settings/membership-plans"/>;
  const selected=data.items.find(x=>x.id===query.edit&&x.status==="Draft");
  return <section className="admin-settings admin-membership" dir="rtl"><header className="admin-settings__header"><h1>طرح‌های عضویت</h1></header><SettingsTabs activePath="/admin/settings/membership-plans"/>
    <p className="admin-settings__availability">این فهرست واقعی طرح‌هاست؛ انتشار در کاتالوگ به معنی دریافت وجه یا اعطای عضویت نیست.</p>
    {query.result==="saved"?<p role="status">عملیات ثبت شد.</p>:query.result==="error"?<p role="alert">عملیات تأیید نشد؛ داده‌ها یا نسخه را دوباره بررسی کنید.</p>:null}
    <section className="admin-settings__panel"><div className="admin-users__table-wrap"><table className="admin-users__live-table"><thead><tr><th>نام طرح</th><th>تعداد استفاده</th><th>سقف تأمین (ریال)</th><th>حق عضویت (ریال)</th><th>وضعیت</th><th>عملیات</th></tr></thead><tbody>
      {data.items.map(item=><tr key={item.id}><td>{item.name}</td><td>{item.uses.toLocaleString("fa-IR")}</td><td>{dashboardRial(item.capRial)}</td><td>{dashboardRial(item.feeRial)}</td><td>{item.status==="Draft"?"پیش‌نویس":item.status==="Published"?"منتشرشده در کاتالوگ":"بایگانی‌شده"}</td><td>{item.status==="Draft"&&<Link href={`/admin/settings/membership-plans?page=${page}&edit=${item.id}`}>ویرایش</Link>}{<form method="post" action="/admin/api/catalog"><input type="hidden" name="action" value="status"/><input type="hidden" name="id" value={item.id}/><input type="hidden" name="revision" value={item.revision}/><input type="hidden" name="status" value={item.status==="Published"?"Suspended":"Published"}/><button type="submit" className="admin-settings__secondary">{item.status==="Published"?"بایگانی طرح":item.status==="Suspended"?"فعال‌سازی مجدد":"انتشار کاتالوگ"}</button></form>}{item.status==="Draft"&&<form method="post" action="/admin/api/catalog"><input type="hidden" name="action" value="status"/><input type="hidden" name="id" value={item.id}/><input type="hidden" name="revision" value={item.revision}/><input type="hidden" name="status" value="Deleted"/><button type="submit" className="admin-settings__secondary">حذف پیش‌نویس</button></form>}</td></tr>)}
      {!data.items.length&&<tr><td colSpan={6}>طرحی برای نمایش وجود ندارد.</td></tr>}</tbody></table></div>
      <nav className="admin-users__live-footer">{page>1&&<Link href={`/admin/settings/membership-plans?page=${page-1}`}>صفحه قبل</Link>}{data.hasMore&&page<10000&&<Link href={`/admin/settings/membership-plans?page=${page+1}`}>صفحه بعد</Link>}</nav>
    </section>
    <MembershipEditor key={selected?.id??"new"} item={selected}/>
  </section>;
}
function MembershipEditor({item}:{item?:MembershipPlan}){
  return <section className="admin-settings__panel"><div className="admin-settings__panel-heading"><h2>{item?"ویرایش پیش‌نویس":"افزودن طرح عضویت"}</h2></div><form method="post" action="/admin/api/catalog"><input type="hidden" name="action" value="member"/><input type="hidden" name="id" value={item?.id??randomUUID()}/><input type="hidden" name="revision" value={item?.revision??0}/><div className="admin-settings__fields">
    <label><span>نام طرح</span><input name="name" required maxLength={120} defaultValue={item?.name}/></label>
    <label><span>تعداد استفاده</span><input name="uses" type="number" min={1} max={100} required defaultValue={item?.uses}/></label>
    <label><span>سقف تأمین به ریال</span><input name="capRial" inputMode="numeric" maxLength={18} required defaultValue={item?.capRial}/></label>
    <label><span>حق عضویت به ریال</span><input name="feeRial" inputMode="numeric" maxLength={18} required defaultValue={item?.feeRial}/></label></div><button className="admin-settings__primary" type="submit">ذخیره پیش‌نویس</button></form>{item&&<Link href="/admin/settings/membership-plans">طرح جدید</Link>}</section>;
}
