import { notFound, redirect } from "next/navigation";
import Link from "next/link";
import { randomUUID } from "node:crypto";
import { isPartnerStaffKind, isStaffNominationId, staffNominationPage } from "@/lib/partnerStaffNominations";
import { delegatedStaffRequest } from "./staffApi";
import styles from "./staff.module.css";

type Query = Record<string,string|string[]|undefined>;
export const dynamic = "force-dynamic";

export default async function PartnerStaffNominationPage({params,searchParams}:{
  params:Promise<{kind:string;id:string}>;searchParams:Promise<Query>;
}) {
  const {kind,id}=await params;
  if (!isPartnerStaffKind(kind) || !isStaffNominationId(id)) notFound();
  const query=await searchParams;
  const page=staffNominationPage(query.page);
  const result=await delegatedStaffRequest(kind,id,{type:"list",page});
  // No fixture fallback on unprovisioned, disabled, denied, or malformed responses.
  if (!result || result.type !== "list") notFound();
  const path="/partner/"+kind+"/"+id+"/staff";
  const retry=isStaffNominationId(query.retry)?query.retry:randomUUID();

  async function update(data:FormData) {
    "use server";
    // Treat the closure parameters, user form and origin as untrusted again.
    if (!isPartnerStaffKind(kind) || !isStaffNominationId(id)) notFound();
    const nominationId=data.get("nominationId"), action=data.get("action");
    if (!isStaffNominationId(nominationId)) redirect(path+"?error=1");
    if (action === "nominate") {
      const userId=data.get("userId");
      if(!isStaffNominationId(userId)) redirect(path+"?error=1&retry="+nominationId);
      const confirmed=await delegatedStaffRequest(kind,id,{type:"nominate",nominationId,userId});
      // Keep the same idempotency key on ambiguous/failed submission.
      redirect(confirmed?.type==="nominate"?path:path+"?error=1&retry="+nominationId);
    }
    if(action === "cancel" && data.get("confirmCancel")==="yes") {
      const confirmed=await delegatedStaffRequest(kind,id,{type:"cancel",nominationId});
      redirect(confirmed?.type==="cancel"?path:path+"?error=1");
    }
    redirect(path+"?error=1");
  }

  return <main dir="rtl" className={styles.page}>
    <header className={styles.header}><h1>معرفی کارکنان {kind==="bank"?"بانک":"سازمان"}</h1><p>فقط فهرست معرفی‌های همین همکار، با تأیید دسترسی از سرویس اصلی.</p></header>
    <p className={styles.notice} role="note">معرفی کارمند به معنی ایجاد حساب، فعال‌سازی دسترسی یا اعطای مجوز مالی نیست. ثبت یا لغو معرفی فقط در صورت وجود اختیار مربوطه تأیید می‌شود.</p>
    {query.error==="1"&&<p className={styles.error} role="alert">عملیات تأیید نشد. فهرست، اختیار و شناسه کاربر را بررسی کنید؛ در صورت تلاش دوباره برای همین معرفی، همان شناسه درخواست حفظ می‌شود.</p>}
    <section className={styles.card}>
      <h2>معرفی کارمند</h2><p>شناسه داخلی کاربر از قبل ثبت‌شده و معرفی‌شده برای همین همکار را وارد کنید؛ شماره موبایل یا کد ملی وارد نکنید. در این بخش نمی‌توان حساب یا رمز ساخت.</p>
      <form action={update} className={styles.form}>
        <input type="hidden" name="action" value="nominate"/><input type="hidden" name="nominationId" value={retry}/>
        <label htmlFor="staff-user-id">شناسه داخلی کاربر</label><input id="staff-user-id" name="userId" required dir="ltr" autoComplete="off" maxLength={36} />
        <button className={styles.primary} type="submit">ثبت معرفی</button>
      </form>
    </section>
    <section className={styles.card}>
      <h2>کارکنان معرفی‌شده</h2>
      {result.page.items.length===0?<p role="status">در این صفحه معرفی فعالی ثبت نشده است.</p>:<div className={styles.tableWrap}>
        <table aria-label="کارکنان معرفی‌شده همین همکار" className={styles.table}>
          <thead><tr><th scope="col">شناسه داخلی کاربر</th><th scope="col">زمان معرفی</th><th scope="col">عملیات</th></tr></thead>
          <tbody>{result.page.items.map(row=><tr key={row.id}><td><bdi>{row.userId}</bdi></td><td>{new Date(row.nominatedAtUtc).toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})}</td><td>
            <form action={update} className={styles.cancelForm}>
              <input type="hidden" name="action" value="cancel"/><input type="hidden" name="nominationId" value={row.id}/>
              <label><input name="confirmCancel" value="yes" type="checkbox" required/>لغو این معرفی را تأیید می‌کنم.</label><button type="submit">لغو معرفی</button>
            </form>
          </td></tr>)}</tbody>
        </table>
      </div>}
      <nav className={styles.pagination} aria-label="صفحه‌بندی کارکنان">
        {page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>}<span>صفحه {page.toLocaleString("fa-IR")}</span>
        {result.page.hasMore&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد</Link>}
      </nav>
    </section>
  </main>;
}
