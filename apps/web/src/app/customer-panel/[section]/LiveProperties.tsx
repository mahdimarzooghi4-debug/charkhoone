import { readCustomerProperties, faCount, faDate } from "@/lib/customerPanelApi";
import { contractLifecycleLabel } from "@/lib/contractFundingData";
import styles from "@/app/user/properties/page.module.css";

export async function LiveProperties({page}:{page:number}){
 const result=await readCustomerProperties(page);const data=result.data;
 return <>
  <p className={styles.supportingText}>املاک مرتبط با قراردادهای ثبت‌شده همین حساب. این فهرست به معنی استعلام مستقل مالکیت نیست؛ نقش و وضعیت از آخرین قرارداد قابل دسترس خوانده می‌شود.</p>
  {!data?<p role="status">اطلاعات املاک در دسترس نیست. لطفاً دوباره تلاش کنید.</p>:<>
   <section className={styles.summaryRow}>
    <div className={styles.summaryPill}><strong className={styles.tenantCount}>{faCount(data.items.filter(x=>x.role==="Tenant").length)}</strong><span>به‌عنوان مستأجر در این صفحه</span></div>
    <div className={styles.summaryPill}><strong className={styles.ownerCount}>{faCount(data.items.filter(x=>x.role==="Owner").length)}</strong><span>به‌عنوان مالک در این صفحه</span></div>
    <div className={styles.summaryPill}><strong className={styles.totalCount}>{faCount(data.items.length)}</strong><span>ملک مرتبط در این صفحه</span></div>
   </section>
   <section className={styles.propertyList}>
    {data.items.length===0?<article className={styles.propertyCard}><h2>هنوز ملک مرتبطی ثبت نشده است.</h2><p>برای شروع، قرارداد اصلی خودنویس را بررسی کنید.</p><a className={styles.primaryAction} href="/user/contracts/register">ثبت قرارداد</a></article>:data.items.map(c=><article key={c.propertyId} className={styles.propertyCard}>
     <div className={styles.cardTop}><div className={styles.badges}><span className={`${styles.badge} ${c.role==="Tenant"?styles.badge_tenant:styles.badge_owner}`}>{c.role==="Tenant"?"مستأجر":"مالک"}</span><span className={`${styles.badge} ${c.status==="Active"?styles.badge_active:styles.badge_progress}`}>{contractLifecycleLabel(c.status)}</span></div><h2>ملک <bdi>{c.propertyId.slice(0,8)}</bdi></h2></div>
     <div className={styles.divider}/><div className={styles.cardBody}><p>آخرین به‌روزرسانی قرارداد: {faDate(c.updatedAtUtc)}</p><p>نشانی و کدپستی از این سرویس در دسترس نیست.</p></div>
     <div className={styles.cardFooter}><a className={styles.primaryAction} href={`/user/contracts?confirmation=${encodeURIComponent(c.contractId)}`}>مشاهده قرارداد</a><a href={`/user/receive-pay?contractId=${encodeURIComponent(c.contractId)}`}>وضعیت مالی قرارداد</a></div>
    </article>)}
   </section>
   <nav aria-label="صفحات املاک">{page>1&&<a href={`/user/properties?page=${page-1}`}>صفحه قبل </a>}<span>صفحه {faCount(page)}</span>{data.hasMore&&<a href={`/user/properties?page=${page+1}`}> صفحه بعد</a>}</nav>
  </>}
 </>;
}
