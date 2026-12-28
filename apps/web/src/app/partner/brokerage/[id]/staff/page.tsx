import { headers } from "next/headers";
import { notFound, redirect } from "next/navigation";
import { isId, staffRequest, brokerageStaffPreparationRequest, employeeAgreementGrantRequest, employeeIssuerRoleRequest, employeeProfitGrantRequest } from "./staffApi";
import { randomUUID } from "node:crypto";
import { parseBrokerageStaffPreparationForm } from "@/lib/brokerageStaffProvisioning";
import styles from "./staff.module.css";
import Link from "next/link";
import { LeftArrow, BrokeragePortalFrame, PortalHeading } from "../../BrokeragePortalFrame";
import { getBrokerageOverview } from "../../portalApi";
import { profitCapabilities, isProfitCapability } from "@/lib/brokerageEmployeeProfitPermissions";
import { brokerageHumanName, identifyBrokerageStaff } from "@/lib/brokerageDisplay";

export const dynamic = "force-dynamic";
const profitLabels={"resources.read":"مشاهده منابع و گردش مالی","profits.report":"ثبت سود واقعی ماهانه","profits.request":"ثبت درخواست پرداخت سود"};
const roles = { manager: "مدیر کارگزاری", viewer: "فقط مشاهده", operations: "عملیات" };

export default async function BrokerageStaffPage({ params, searchParams }: {
  params: Promise<{ id: string }>;
  searchParams: Promise<{ error?: string; preparationPage?: string }>;
}) {
  const { id } = await params;
  if (!isId(id)) notFound();
  const [staff, partner] = await Promise.all([staffRequest(id), getBrokerageOverview(id)]);
  if (!staff || !partner) notFound();
  const path = `/partner/brokerage/${id}/staff`;
  const query=await searchParams;
  const error = query.error === "1";
  const preparationPage=/^[1-9][0-9]{0,4}$/.test(query.preparationPage??"")?Number(query.preparationPage):1;
  const prepared=preparationPage<=10000?await brokerageStaffPreparationRequest(id,{type:"list",page:preparationPage}):null;
  const workspace=prepared?.type==="list"?prepared.data:null;
  const requestId=randomUUID();
  const grants=await employeeAgreementGrantRequest(id,{type:"list"});
  const agreementGrants=grants?.type==="list"?grants.data:null;
  const profitResult=await employeeProfitGrantRequest(id,{type:"list"});
  const profitGrants=profitResult?.type==="list"?profitResult.data:null;
  const rolesStatus=await employeeIssuerRoleRequest(id,{type:"list"});
  const issuerRoles=rolesStatus?.type==="list"?rolesStatus.data:null;

  async function prepare(data:FormData){
    "use server";
    const input=parseBrokerageStaffPreparationForm(data);
    if(!input)redirect(path+"?error=1");
    const response=await brokerageStaffPreparationRequest(id,{type:"prepare",input});
    redirect(response?.type==="prepare"?path:path+"?error=1");
  }
  async function advance(data:FormData){
    "use server";
    const requestId=data.get("requestId"),action=data.get("action");
    if(typeof requestId!=="string"||!isId(requestId)||data.get("confirm")!=="yes"||(action!=="activate"&&action!=="prepare-membership"))redirect(path+"?error=1");
    const response=await brokerageStaffPreparationRequest(id,{type:action,requestId});
    redirect(response?.type===action?path:path+"?error=1");
  }

  async function issuerRole(data:FormData){
    "use server";
    const userId=data.get("userId");
    if(typeof userId!=="string"||!isId(userId)||data.get("confirm")!=="yes")redirect(path+"?error=1");
    const current=await employeeIssuerRoleRequest(id,{type:"list"});
    if(current?.type!=="list"||!current.data.items.some(x=>x.userId===userId))redirect(path+"?error=1");
    const response=await employeeIssuerRoleRequest(id,{type:"issue",userId});
    redirect(response?.type==="issue"?path:path+"?error=1");
  }
  async function agreementAccess(data:FormData){
    "use server";
    const userId=data.get("userId"),action=data.get("action");
    if(typeof userId!=="string"||!isId(userId)||(action!=="grant"&&action!=="revoke")||data.get("confirm")!=="yes")redirect(path+"?error=1");
    const current=await employeeAgreementGrantRequest(id,{type:"list"});
    if(current?.type!=="list"||action==="grant"&&(!current.data.canGrant||!current.data.eligibleUserIds.includes(userId))||
       action==="revoke"&&!current.data.items.some(x=>x.userId===userId))redirect(path+"?error=1");
    const response=await employeeAgreementGrantRequest(id,{type:action,userId});
    redirect(response?.type===action?path:path+"?error=1");
  }
  async function profitAccess(data:FormData){
    "use server";
    const userId=data.get("userId"),capability=data.get("capability"),action=data.get("action");
    if(typeof userId!=="string"||!isId(userId)||!isProfitCapability(capability)||(action!=="grant"&&action!=="revoke")||data.get("confirm")!=="yes")redirect(path+"?error=1");
    const current=await employeeProfitGrantRequest(id,{type:"list"});
    if(current?.type!=="list"||action==="grant"&&(!current.data.canGrant||!current.data.eligibleUserIds.includes(userId))||
       action==="revoke"&&!current.data.items.some(x=>x.userId===userId&&x.capability===capability))redirect(path+"?error=1");
    const response=await employeeProfitGrantRequest(id,{type:action,userId,capability});
    redirect(response?.type===action?path:path+"?error=1");
  }
  async function update(data: FormData) {
    "use server";
    const origin = process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN;
    if (!origin || (await headers()).get("origin") !== origin) notFound();
    const userId = data.get("userId");
    const role = data.get("role");
    const action = data.get("action");
    if (typeof userId !== "string" || !isId(userId)) redirect(path + "?error=1");
    if (action !== "activate" && action !== "deactivate") redirect(path + "?error=1");
    if (action === "activate" && role !== "viewer" && role !== "operations") redirect(path + "?error=1");
    const current=await staffRequest(id);
    if(!current||!identifyBrokerageStaff(current,userId))redirect(path+"?error=1");
    const result = await staffRequest(id, action === "deactivate"
      ? { userId, active: false } : { userId, active: true, role: role as "viewer" | "operations" });
    const confirmed=result?.length===1&&result[0].userId===userId&&result[0].isActive===(action==="activate")&&(action==="deactivate"||result[0].role===role);
    redirect(confirmed ? path : path + "?error=1");
  }

  return <BrokeragePortalFrame partner={partner} active="settings">
    <PortalHeading title="کارکنان کارگزاری" description="مدیریت کارکنان و اختیارات همین مجموعه"/><section className="brokerage-live-surface brokerage-section"><Link href={`/partner/brokerage/${id}/settings`} className={styles.back}>تنظیمات <LeftArrow/></Link>
    <p>کاربران معرفی‌شده و نقش‌ آن‌ها را در این بخش مدیریت کنید.</p>
    {error && <p role="alert">تغییر ثبت نشد. دسترسی و وضعیت تازهٔ کاربر را بررسی کنید.</p>}
    {workspace&&<section aria-label="ایجاد حساب کارکنان" className={styles.preparation}>
      <h2>ایجاد حساب کارمند جدید</h2>
      <p>کارمند شماره موبایل خودش را تأیید و رمز عبور را شخصاً انتخاب می‌کند. پس از تأیید، مدیر همین کارگزاری می‌تواند حساب و عضویت محلی را آماده کند؛ ایجاد حساب به‌تنهایی دسترسی عملیاتی یا اجازه مالی نمی‌دهد.</p>
      <form action={prepare} className={styles.prepareForm}>
        <input type="hidden" name="requestId" value={requestId}/>
        <label>نام <input name="firstName" required maxLength={100} autoComplete="off"/></label>
        <label>نام خانوادگی <input name="lastName" required maxLength={100} autoComplete="off"/></label>
        <label>نام کاربری <input name="username" required minLength={3} maxLength={120} dir="ltr" autoComplete="off"/></label>
        <label>موبایل کارمند <input name="mobile" required maxLength={11} inputMode="numeric" dir="ltr" autoComplete="off"/></label>
        <label className={styles.check}><input name="confirm" value="yes" type="checkbox" required/>تأیید می‌کنم این حساب برای کارمند همین کارگزاری است.</label>
        <button type="submit">آماده‌سازی حساب</button>
      </form>
      <h3>درخواست‌های حساب همین کارگزاری</h3>
      {workspace.items.length===0&&<p role="status">هنوز درخواستی ثبت نشده است.</p>}
      <ul className={styles.people}>{workspace.items.map(entry=><li key={entry.id} className={styles.person}>
        <div><strong>{entry.staffDisplayName}</strong><p>پایان موبایل: {entry.mobileSuffix.replace(/\d/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)])}</p>
          <p>{entry.membershipPrepared?"عضویت محلی آماده":entry.state==="created"&&entry.activationState==="activated"?"حساب فعال؛ در انتظار آماده‌سازی عضویت":entry.state==="created"&&entry.activationState==="not_started"?"در انتظار تأیید موبایل و رمز عبور":"در انتظار بررسی نتیجه حساب"}</p></div>
        {entry.state==="created"&&!entry.membershipPrepared&&(entry.activationState==="not_started"||entry.activationState==="activated")&&<form action={advance} className={styles.controls}>
          <input type="hidden" name="requestId" value={entry.id}/><label className={styles.check}><input type="checkbox" name="confirm" value="yes" required/>تأیید درخواست همین کارمند</label>
          <button type="submit" name="action" value={entry.activationState==="activated"?"prepare-membership":"activate"}>{entry.activationState==="activated"?"آماده‌سازی عضویت":"فعال‌سازی بعد از تأیید رمز"}</button>
        </form>}
      </li>)}</ul>
      <nav className={styles.pager} aria-label="صفحه‌بندی درخواست‌ها">
        {workspace.page>1&&<Link href={path+"?preparationPage="+(workspace.page-1)}>صفحه قبل</Link>}
        <span>صفحه {workspace.page.toLocaleString("fa-IR")}</span>
        {workspace.hasMore&&workspace.page<10000&&<Link href={path+"?preparationPage="+(workspace.page+1)}>صفحه بعد</Link>}
      </nav>
    </section>}
    <div className={styles.reportActions}><h2>عضویت‌های محلی کارکنان</h2><a href={"/partner/brokerage/"+id+"/reports/brokerage-staff"} className={styles.reportLink} download>دریافت خروجی اکسل</a></div>
    <p>سمت ثبت‌شده در این فهرست، جایگزین احراز هویت یا مجوز عملیاتی نیست.</p>
    {staff.length === 0 && <p role="status">هنوز کاربری معرفی نشده است.</p>}
    <ul className={styles.people}>{staff.map(user => <li key={user.userId} className={styles.person}>
      <div>
        <strong>{brokerageHumanName(user.name) ?? "نام ثبت نشده"}</strong>
        <p>{user.role ? roles[user.role] : "در انتظار تعیین سمت"} <span className={user.isActive?styles.active:styles.inactive}>{user.isActive ? "فعال" : "غیرفعال"}</span></p>
      </div>
      {identifyBrokerageStaff(staff,user.userId) && <form action={update} className={styles.controls}>
        <input type="hidden" name="userId" value={user.userId} />
        <label>نقش <select name="role" defaultValue={user.role || "viewer"}>
          <option value="viewer">{roles.viewer}</option><option value="operations">{roles.operations}</option>
        </select></label>
        <button type="submit" name="action" value="activate">{user.isActive ? "ذخیره سمت" : "فعال‌کردن عضویت"}</button>
        {user.isActive && <button type="submit" name="action" value="deactivate">غیرفعال‌کردن عضویت</button>}
      </form>}
      {issuerRoles?.items.some(x=>x.userId===user.userId)&&<div className={styles.employeeCapability}>
        <strong>نقش ورود کارکنان</strong><span>{issuerRoles.items.find(x=>x.userId===user.userId)?.state==="assigned"?"آخرین نتیجه: نقش صادرکننده هویت تأیید شد":issuerRoles.items.find(x=>x.userId===user.userId)?.state?"آخرین نتیجه: در انتظار بررسی":"نقش ورود هنوز بررسی نشده است."}</span>
        <p>این نقش جایگزین اختیارات عملیاتی نیست. نتیجه نامشخص فقط بررسی می‌شود و صدور تکراری انجام نمی‌شود.</p>
        <form action={issuerRole} className={styles.controls}><input type="hidden" name="userId" value={user.userId}/><label className={styles.check}><input name="confirm" value="yes" type="checkbox" required/>تأیید بررسی نقش همین کارمند</label><button type="submit">بررسی و آماده‌سازی نقش ورود</button></form>
      </div>}
      {agreementGrants&&user.role!=="manager"&&<div className={styles.employeeCapability}>
        <strong>اختیار مشاهده توافق‌های کارگزاری</strong><span>{agreementGrants.items.some(x=>x.userId===user.userId&&x.granted)?"مجاز":"غیرمجاز"}</span>
        {agreementGrants.canGrant&&agreementGrants.eligibleUserIds.includes(user.userId)&&!agreementGrants.items.some(x=>x.userId===user.userId&&x.granted)&&<form action={agreementAccess} className={styles.controls}>
          <input type="hidden" name="userId" value={user.userId}/><label className={styles.check}><input name="confirm" value="yes" type="checkbox" required/>تأیید اختیار مشاهده توافق‌ها</label><button name="action" value="grant" type="submit">اعطای اختیار</button>
        </form>}
        {agreementGrants.items.some(x=>x.userId===user.userId)&&<form action={agreementAccess} className={styles.controls}>
          <input type="hidden" name="userId" value={user.userId}/><label className={styles.check}><input name="confirm" value="yes" type="checkbox" required/>تأیید لغو اختیار</label><button name="action" value="revoke" type="submit">لغو اختیار مشاهده</button>
        </form>}
      </div>}
      {profitGrants&&user.role!=="manager"&&<div className={styles.employeeCapability}>
        <strong>اختیارات منابع و سود</strong>
        <p>اختیار ثبت درخواست پرداخت، مجوز برداشت وجه نیست.</p>
        {profitCapabilities.map(capability=>{
          const grant=profitGrants.items.find(x=>x.userId===user.userId&&x.capability===capability);
          return <div key={capability}>
            <strong>{profitLabels[capability]}</strong><span>{grant?.granted?"مجاز":"غیرمجاز"}</span>
            {profitGrants.canGrant&&profitGrants.eligibleUserIds.includes(user.userId)&&!grant?.granted&&<form action={profitAccess} className={styles.controls}>
              <input type="hidden" name="userId" value={user.userId}/><input type="hidden" name="capability" value={capability}/>
              <label className={styles.check}><input name="confirm" value="yes" type="checkbox" required/>تأیید اعطای اختیار</label><button name="action" value="grant" type="submit">اعطای اختیار</button>
            </form>}
            {grant&&<form action={profitAccess} className={styles.controls}>
              <input type="hidden" name="userId" value={user.userId}/><input type="hidden" name="capability" value={capability}/>
              <label className={styles.check}><input name="confirm" value="yes" type="checkbox" required/>تأیید لغو اختیار</label><button name="action" value="revoke" type="submit">لغو اختیار</button>
            </form>}
          </div>;
        })}
      </div>}
      {user.role!=="manager"&&!identifyBrokerageStaff(staff,user.userId)&&<small>نام کاربر مشخص نیست.</small>}
    </li>)}</ul>
  </section></BrokeragePortalFrame>;
}
