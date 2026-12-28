import { notFound, redirect } from "next/navigation";
import Link from "next/link";
import {randomUUID} from "node:crypto";
import { isPartnerStaffKind, isStaffNominationId, staffNominationPage, isStaffReadCapability, type StaffReadCapability } from "@/lib/partnerStaffNominations";
import { delegatedStaffRequest } from "./staffApi";
import styles from "./staff.module.css";
import { OrganizationPortalFrame } from "../../OrganizationPanel";
import { organizationContext } from "../../organizationContext";
import { requestOrganizationOverview } from "@/lib/organizationOverview";
import { organizationManagerDisplayName } from "@/lib/organizationPresentation";
import { BankPortalFrame } from "../../BankPortalFrame";
import { bankReadContext } from "../../bankReadContext";
import { requestBankReadPage, bankManagerDisplayName } from "@/lib/bankReadSummary";
import { bankHumanName } from "@/lib/bankDisplay";
import { readFundingEvidence } from "@/lib/bankFundingEvidence";

type Query = Record<string,string|string[]|undefined>;
export const dynamic = "force-dynamic";
export default async function PartnerStaffNominationPage({params,searchParams}:{
  params:Promise<{kind:string;id:string}>;searchParams:Promise<Query>;
}) {
 const {kind,id}=await params;
 if(!isPartnerStaffKind(kind)||!isStaffNominationId(id))notFound();
 const query=await searchParams,page=staffNominationPage(query.page);
 const result=await delegatedStaffRequest(kind,id,{type:"workspace",page});
 if(!result||result.type!=="workspace")notFound();
 const {workspace}=result;
 const lifecyclePage=staffNominationPage(query.lifecyclePage);
 const lifecycle=workspace.canPrepareAccounts?await delegatedStaffRequest(kind,id,{type:"preparations",page:lifecyclePage}):null;
 const preparations=lifecycle?.type==="preparations"?lifecycle.preparations:null;
 const roleStatus=workspace.canList&&workspace.canNominate?await delegatedStaffRequest(kind,id,{type:"issuerRoles"}):null;
 const issuerRoles=roleStatus?.type==="issuerRoles"?roleStatus.roles:null;
 const capabilities:{cap:StaffReadCapability;label:string}[]=kind==="bank"?[{cap:"plans",label:"مشاهده طرح‌ها"},{cap:"requests",label:"مشاهده پرونده‌های ارجاع‌شده"}]:[{cap:"plans",label:"مشاهده طرح‌ها"},{cap:"cases",label:"مشاهده وضعیت درخواست‌ها"},{cap:"roster",label:"مشاهده فهرست افراد مشمول"},{cap:"roster-register",label:"ثبت افراد مشمول"}];
 const accesses=workspace.canList&&workspace.canNominate?await Promise.all(capabilities.map(async ({cap,label})=>{const reply=await delegatedStaffRequest(kind,id,{type:"planAccess",capability:cap});return {cap,label,access:reply?.type==="planAccess"?reply.access:null};})):[];

 const identifiable=(rows:typeof workspace.items,row:typeof workspace.items[number])=>row.displayName!==null&&rows.filter(x=>x.displayName===row.displayName).length===1;
 const path="/partner/"+kind+"/"+id+"/staff";
 const back="/partner/"+kind+"/"+id+"/settings";

 async function cancel(data:FormData){
  "use server";
  if(!isPartnerStaffKind(kind)||!isStaffNominationId(id))notFound();
  const nominationId=data.get("nominationId");
  if(!isStaffNominationId(nominationId)||data.get("confirmCancel")!=="yes")redirect(path+"?error=1");
  // Check current list scope and independent cancel authority again. A
  // nomination without a human-readable name cannot be safely selected here.
  const current=await delegatedStaffRequest(kind,id,{type:"workspace",page});
  if(current?.type!=="workspace"||!current.workspace.canList||!current.workspace.canCancel||
    !current.workspace.items.some(row=>row.id===nominationId&&row.displayName!==null&&current.workspace.items.filter(x=>x.displayName===row.displayName).length===1))redirect(path+"?error=1");
  const confirmed=await delegatedStaffRequest(kind,id,{type:"cancel",nominationId});
  redirect(confirmed?.type==="cancel"?path+"?page="+page:path+"?error=1");
 }
 async function prepare(data:FormData){
  "use server";
  if(!isPartnerStaffKind(kind)||!isStaffNominationId(id)||data.get("confirm")!=="yes")notFound();
  const requestId=data.get("requestId");
  const read=(key:string)=>typeof data.get(key)==="string"?String(data.get(key)).trim():"";
  const mobile=read("mobile").replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x06f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x0660));
  const current=await delegatedStaffRequest(kind,id,{type:"workspace",page});
  if(!isStaffNominationId(requestId)||current?.type!=="workspace"||!current.workspace.canPrepareAccounts)redirect(path+"?error=1");
  const result=await delegatedStaffRequest(kind,id,{type:"prepare",nominationId:requestId,username:read("username"),mobile,firstName:read("firstName"),lastName:read("lastName")});
  redirect(path+(result?.type==="prepare"?"?prepared=1":"?error=1"));
 }
 async function issueRole(data:FormData){
  "use server";
  if(!isPartnerStaffKind(kind)||!isStaffNominationId(id)||data.get("confirm")!=="yes")notFound();
  const nominationId=data.get("nominationId");
  if(!isStaffNominationId(nominationId))redirect(path+"?error=1");
  const current=await delegatedStaffRequest(kind,id,{type:"issuerRoles"});
  if(current?.type!=="issuerRoles"||!current.roles.items.some(x=>x.nominationId===nominationId))redirect(path+"?error=1");
  const response=await delegatedStaffRequest(kind,id,{type:"issueRole",nominationId});
  redirect(response?.type==="issueRole"?path:path+"?error=1");
 }
 async function changePlanAccess(data:FormData){
  "use server";
  if(!isPartnerStaffKind(kind)||!isStaffNominationId(id)||data.get("confirm")!=="yes")notFound();
  const nominationId=data.get("nominationId"),action=data.get("action"),capability=data.get("capability");
  if(!isStaffNominationId(nominationId)||!isStaffReadCapability(kind,capability)||(action!=="grantPlan"&&action!=="revokePlan"))redirect(path+"?error=1");
  const current=await delegatedStaffRequest(kind,id,{type:"workspace",page});
  if(current?.type!=="workspace"||!current.workspace.canList||!current.workspace.items.some(row=>row.id===nominationId&&identifiable(current.workspace.items,row)))redirect(path+"?error=1");
  const response=await delegatedStaffRequest(kind,id,{type:action,nominationId,capability});
  redirect(response?.type===action?path:path+"?error=1");
 }
 async function staffLifecycle(data:FormData){
  "use server";
  if(!isPartnerStaffKind(kind)||!isStaffNominationId(id)||data.get("confirm")!=="yes")notFound();
  const requestId=data.get("requestId"),action=data.get("action");
  if(!isStaffNominationId(requestId)||(action!=="activate"&&action!=="bind"))redirect(path+"?error=1");
  const current=await delegatedStaffRequest(kind,id,{type:"workspace",page});
  if(current?.type!=="workspace"||!current.workspace.canPrepareAccounts)redirect(path+"?error=1");
  const response=await delegatedStaffRequest(kind,id,{type:action,nominationId:requestId});
  redirect(response?.type===action?path:path+"?error=1");
 }
 async function nominateCandidate(data:FormData){
  "use server";
  if(!isPartnerStaffKind(kind)||!isStaffNominationId(id)||data.get("confirm")!=="yes")notFound();
  const requestId=data.get("requestId"),candidate=data.get("candidate");
  const current=await delegatedStaffRequest(kind,id,{type:"workspace",page});
  if(!isStaffNominationId(requestId)||!isStaffNominationId(candidate)||current?.type!=="workspace"||
      !current.workspace.canPrepareAccounts||!current.workspace.candidates?.some(c=>c.id===candidate))redirect(path+"?error=1");
  const result=await delegatedStaffRequest(kind,id,{type:"nominateCandidate",nominationId:requestId,provisioningId:candidate});
  redirect(path+(result?.type==="nominateCandidate"?"?nominated=1":"?error=1"));
 }
 const content=<div dir="rtl" className={styles.page}>
  <header className={styles.header}><div><p>تنظیمات / کارکنان</p><h1>مدیریت کارکنان {kind==="bank"?"بانک":"سازمان"}</h1><p>مرور و مدیریت کارکنان</p></div><Link href={back} className={styles.back}>بازگشت به تنظیمات ←</Link></header>
  {query.prepared==="1"&&<p role="status">حساب غیرفعال ایجاد شد؛ صاحب حساب باید موبایل خود را تأیید و رمز را انتخاب کند. {preparations?"مدیر همین مجموعه پس از تأیید موبایل و رمز، حساب را فعال و متصل می‌کند.":"مدیر سامانه پس از بررسی، حساب را فعال و متصل می‌کند."}</p>}
  {query.nominated==="1"&&<p role="status">معرفی کارمند ثبت شد. دسترسی عملیاتی جداگانه است.</p>}
  {query.error==="1"&&<p className={styles.error} role="alert">نتیجه تغییر مشخص نیست. وضعیت کارمند را بررسی کنید.</p>}
  <section className={styles.card}>
    <div className={styles.sectionHeading}><h2>معرفی کارمند</h2><span className={styles.pill}>{workspace.nominationCandidatesAvailable?"حساب آماده":workspace.canNominate?"بدون حساب آماده":"دسترسی ندارد"}</span></div>
    {workspace.canPrepareAccounts&&workspace.candidates?.length?<form action={nominateCandidate} className={styles.cancelForm}><input type="hidden" name="requestId" value={randomUUID()}/><label>حساب تأییدشده همین مجموعه <select name="candidate" required defaultValue=""><option value="" disabled>انتخاب کارمند</option>{workspace.candidates.map(c=><option key={c.id} value={c.id}>{c.displayName} — پایان موبایل {c.mobileSuffix.replace(/\d/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)])}</option>)}</select></label><label><input type="checkbox" name="confirm" value="yes" required/>تأیید معرفی</label><button type="submit">معرفی کارمند</button></form>:<p>{workspace.canNominate?"کاربری برای معرفی در دسترس نیست.":"شما دسترسی معرفی کارکنان ندارید."}</p>}
    <p className={styles.notice}>معرفی کارمند، حساب جدید یا دسترسی مالی ایجاد نمی‌کند.</p>
  </section>
  {workspace.canPrepareAccounts&&<section className={styles.card}>
    <h2>تعریف حساب کارمند جدید</h2><p>حساب فقط برای همین مجموعه و ابتدا غیرفعال ساخته می‌شود. صاحب حساب رمز و موبایل خود را تأیید می‌کند؛ {preparations?"مدیر همین مجموعه فعال‌سازی و اتصال حساب را انجام می‌دهد.":"مدیر سامانه فعال‌سازی و اتصال حساب را بررسی می‌کند."} پس از آن حساب آماده معرفی خواهد بود.</p>
    <form action={prepare} className={styles.provisioningForm}><input type="hidden" name="requestId" value={randomUUID()}/>
      <label>نام <input name="firstName" required maxLength={100}/></label>
      <label>نام خانوادگی <input name="lastName" required maxLength={100}/></label>
      <label>نام کاربری <input name="username" required minLength={3} maxLength={120} autoComplete="off" dir="ltr"/></label>
      <label>موبایل صاحب حساب <input name="mobile" required maxLength={11} inputMode="numeric" dir="ltr" autoComplete="off"/></label>
      <label><input type="checkbox" name="confirm" value="yes" required/>تأیید درخواست ساخت حساب</label><button type="submit">ایجاد حساب غیرفعال</button>
    </form>
  </section>}
  {preparations&&<section className={styles.card}>
    <h2>وضعیت درخواست‌های حساب همین مجموعه</h2>
    <p>فعال‌سازی فقط پس از اثبات رمز و موبایل کارمند انجام می‌شود. اتصال حساب و معرفی کارمند به‌تنهایی دسترسی مالی ایجاد نمی‌کند.</p>
    {preparations.items.length===0?<p role="status">هنوز درخواستی ثبت نشده است.</p>:<div className={styles.tableWrap}><table className={styles.table} aria-label="درخواست‌های حساب کارکنان">
      <thead><tr><th>نام و نام خانوادگی</th><th>پایان موبایل</th><th>وضعیت حساب</th><th>اقدام</th></tr></thead>
      <tbody>{preparations.items.map(row=><tr key={row.id}><td>{row.staffDisplayName}</td><td>{row.mobileSuffix.replace(/\d/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)])}</td><td>{row.accountBound?"حساب متصل؛ امکان معرفی":row.state==="created"&&row.activationState==="activated"?"حساب فعال؛ در انتظار اتصال":row.state==="created"&&row.activationState==="not_started"?"در انتظار تأیید موبایل و رمز":"در انتظار بررسی نتیجه حساب"}</td><td>
      {row.state==="created"&&!row.accountBound&&(row.activationState==="not_started"||row.activationState==="activated")&&<form action={staffLifecycle} className={styles.cancelForm}><input type="hidden" name="requestId" value={row.id}/><label><input type="checkbox" name="confirm" value="yes" required/>تأیید همین درخواست</label><button className={styles.primary} type="submit" name="action" value={row.activationState==="activated"?"bind":"activate"}>{row.activationState==="activated"?"اتصال حساب":"فعال‌سازی بعد از تأیید رمز"}</button></form>}
      </td></tr>)}</tbody></table></div>}
    <nav className={styles.pagination} aria-label="صفحه‌بندی درخواست‌ها">{preparations.page>1&&<Link href={path+"?page="+page+"&lifecyclePage="+(preparations.page-1)}>صفحه قبل</Link>}<span>صفحه {preparations.page.toLocaleString("fa-IR")}</span>{preparations.hasMore&&preparations.page<10000&&<Link href={path+"?page="+page+"&lifecyclePage="+(preparations.page+1)}>صفحه بعد ←</Link>}</nav>
  </section>}
  <section className={styles.card}>
    <div className={styles.sectionHeading}><h2>کارکنان</h2>{workspace.canList&&<div className={styles.reportActions}><span className={styles.count}>{workspace.items.length.toLocaleString("fa-IR")} نفر در این صفحه</span><a className={styles.reportLink} href={"/partner/"+kind+"/"+id+"/reports/"+(kind==="bank"?"bank-staff":"organization-staff")} download>دریافت خروجی اکسل</a></div>}</div>
    {!workspace.canList?<p role="status">شما دسترسی مشاهده کارکنان ندارید.</p>:workspace.items.length===0?<p role="status">در این صفحه معرفی فعالی ثبت نشده است.</p>:<div className={styles.tableWrap}>
      <table aria-label="کارکنان" className={styles.table}><thead><tr><th scope="col">نام ثبت‌شده در حساب</th><th scope="col">زمان معرفی</th><th scope="col">وضعیت</th><th scope="col">عملیات</th></tr></thead>
       <tbody>{workspace.items.map(row=><tr key={row.id}><td>{row.displayName??"نام ثبت نشده"}</td><td>{new Date(row.nominatedAtUtc).toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})}</td><td><span className={styles.activePill}>معرفی شده</span></td><td>
        {workspace.canCancel&&identifiable(workspace.items,row)?<form action={cancel} className={styles.cancelForm}><input type="hidden" name="nominationId" value={row.id}/><label><input name="confirmCancel" value="yes" type="checkbox" required/>تأیید لغو معرفی</label><button type="submit">لغو معرفی</button></form>:<span className={styles.muted}>{!identifiable(workspace.items,row)?"نام کاربر مشخص نیست":"دسترسی لغو ندارید"}</span>}
        {issuerRoles?.items.some(x=>x.nominationId===row.id)&&<div className={styles.roleState}>
          <p>{issuerRoles.items.find(x=>x.nominationId===row.id)?.state==="assigned"?"نقش ورود در صادرکننده هویت تأیید شده است":issuerRoles.items.find(x=>x.nominationId===row.id)?.state?"نقش ورود در انتظار بررسی":"نقش ورود هنوز بررسی نشده است"}</p>
          <form action={issueRole} className={styles.cancelForm}><input type="hidden" name="nominationId" value={row.id}/><label><input type="checkbox" name="confirm" value="yes" required/>تأیید نقش همین کارمند</label><button name="action" value="issue" type="submit">بررسی و آماده‌سازی نقش ورود</button></form>
        </div>}
        {identifiable(workspace.items,row)&&issuerRoles?.items.some(x=>x.nominationId===row.id&&x.state==="assigned")&&accesses.map(({cap,label,access})=>access&&<div key={cap} className={styles.roleState}>
          <p>{label}: {access.grantedNominationIds.includes(row.id)?"مجاز":"بدون دسترسی"}</p>
          {(access.canGrant||access.grantedNominationIds.includes(row.id))&&<form action={changePlanAccess} className={styles.cancelForm}><input type="hidden" name="nominationId" value={row.id}/><input type="hidden" name="capability" value={cap}/><label><input type="checkbox" name="confirm" value="yes" required/>تأیید همین کارمند</label><button name="action" value={access.grantedNominationIds.includes(row.id)?"revokePlan":"grantPlan"} type="submit">{access.grantedNominationIds.includes(row.id)?"لغو ":"اجازه "}{label}</button></form>}
        </div>)}

       </td></tr>)}</tbody></table>
    </div>}
    {workspace.canList&&<nav className={styles.pagination} aria-label="صفحه‌بندی کارکنان">{page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>{workspace.hasMore&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد ←</Link>}</nav>}
  </section>
 </div>;
 if(kind==="organization"){
  const context=await organizationContext(),overview=await requestOrganizationOverview(context,id,1);
  if(!overview)notFound();
  return <OrganizationPortalFrame id={id} name={overview.organization.name} managerName={organizationManagerDisplayName(context.authorization)} section="settings">{content}</OrganizationPortalFrame>;
 }
 const context=await bankReadContext(),summary=await requestBankReadPage(context,id,1);
 if(!summary)notFound();
 const funding=await readFundingEvidence(id,1,1);
 return <BankPortalFrame id={id} bankName={summary.bankName} managerName={bankHumanName(bankManagerDisplayName(context.authorization))} section="settings" allowLogout={context.allowInternalApiHttp} funding={!!funding}>{content}</BankPortalFrame>;
}
