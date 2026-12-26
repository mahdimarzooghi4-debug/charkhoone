import { notFound, redirect } from "next/navigation";
import Link from "next/link";
import { isPartnerStaffKind, isStaffNominationId, staffNominationPage } from "@/lib/partnerStaffNominations";
import { delegatedStaffRequest } from "./staffApi";
import styles from "./staff.module.css";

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
 return <main dir="rtl" className={styles.page}>
  <header className={styles.header}><div><p>تنظیمات / کارکنان</p><h1>مدیریت کارکنان {kind==="bank"?"بانک":"سازمان"}</h1><p>مرور و مدیریت کارکنان معرفی‌شده</p></div><Link href={back} className={styles.back}>بازگشت به تنظیمات ←</Link></header>
  {query.error==="1"&&<p className={styles.error} role="alert">عملیات تأیید نشد. لطفاً اختیار و وضعیت معرفی را بررسی کنید.</p>}
  <section className={styles.card}>
    <div className={styles.sectionHeading}><h2>معرفی کارمند</h2><span className={styles.pill}>{workspace.canNominate?"بدون حساب آماده":"دسترسی ندارد"}</span></div>
    <p>{workspace.canNominate?"در حال حاضر حساب آماده و دارای دسترسی معتبر برای معرفی در دسترس نیست.":"اختیار معرفی کارکنان برای این حساب ثبت نشده است."}</p>
    <p className={styles.notice}>معرفی کارمند، حساب جدید یا دسترسی مالی ایجاد نمی‌کند.</p>
  </section>
  <section className={styles.card}>
    <div className={styles.sectionHeading}><h2>کارکنان معرفی‌شده</h2>{workspace.canList&&<span className={styles.count}>{workspace.items.length.toLocaleString("fa-IR")} نفر در این صفحه</span>}</div>
    {!workspace.canList?<p role="status">اختیار مشاهده فهرست کارکنان برای این حساب ثبت نشده است.</p>:workspace.items.length===0?<p role="status">در این صفحه معرفی فعالی ثبت نشده است.</p>:<div className={styles.tableWrap}>
      <table aria-label="کارکنان معرفی‌شده" className={styles.table}><thead><tr><th scope="col">نام ثبت‌شده در حساب</th><th scope="col">زمان معرفی</th><th scope="col">وضعیت</th><th scope="col">عملیات</th></tr></thead>
       <tbody>{workspace.items.map(row=><tr key={row.id}><td>{row.displayName??"نام ثبت نشده"}</td><td>{new Date(row.nominatedAtUtc).toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})}</td><td><span className={styles.activePill}>معرفی شده</span></td><td>
        {workspace.canCancel&&identifiable(workspace.items,row)?<form action={cancel} className={styles.cancelForm}><input type="hidden" name="nominationId" value={row.id}/><label><input name="confirmCancel" value="yes" type="checkbox" required/>تأیید لغو معرفی</label><button type="submit">لغو معرفی</button></form>:<span className={styles.muted}>{!identifiable(workspace.items,row)?"هویت قابل تشخیص نیست":"اختیار لغو ثبت نشده"}</span>}
       </td></tr>)}</tbody></table>
    </div>}
    {workspace.canList&&<nav className={styles.pagination} aria-label="صفحه‌بندی کارکنان">{page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>{workspace.hasMore&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد ←</Link>}</nav>}
  </section>
 </main>
}
