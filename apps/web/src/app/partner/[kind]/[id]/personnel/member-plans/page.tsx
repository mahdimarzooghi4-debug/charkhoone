import Link from "next/link";
import {notFound} from "next/navigation";
import {OrganizationPortalFrame} from "../../../OrganizationPanel";
import {organizationContext} from "../../../organizationContext";
import {isStaffNominationId as validId} from "@/lib/partnerStaffNominations";
import {memberPlanRequest,memberPlansEnabled} from "@/lib/organizationMemberPlans";
import AssignmentForm from "./AssignmentForm";
import styles from "../../../organization-product.module.css";
export const dynamic="force-dynamic";
export default async function MemberPlansPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{member?:string;result?:string}>}){
 const {kind,id}=await params;const q=await searchParams;if(kind!=="organization"||!validId(id)||!memberPlansEnabled()||q.member!==undefined&&!validId(q.member))notFound();
 const data=await memberPlanRequest(await organizationContext(),id,"read");if(!data||data===true||q.member&&!data.members.some(m=>m.id===q.member))notFound();
 const base="/partner/organization/"+id+"/personnel",url=base+"/member-plans";
 return <OrganizationPortalFrame id={id} name={data.organizationName} section="personnel">
  <header className={styles.header}><div className={styles.headerCopy}><p className={styles.breadcrumb}>پنل سازمان / پرسنل</p><h1>تخصیص طرح به پرسنل</h1><p>برای هر فرد یا گروه، طرح بانکی و سهم سازمان را مشخص کنید.</p></div><Link href={base} className={styles.rosterSecondary}>بازگشت به پرسنل ‹</Link></header>
  {q.result&&<p role="status" className={q.result==="saved"?styles.rosterSuccess:styles.rosterError}>{q.result==="saved"?"تغییرات ثبت شد.":"ثبت انجام نشد. اطلاعات انتخاب‌شده را بررسی کنید."}</p>}
  <section className={styles.surface}><div className={styles.sectionHeading}><h2>تخصیص طرح‌ها</h2></div>{data.members.length&&data.plans.length?<AssignmentForm data={data} action={url+"/actions"} selectedMember={q.member}/>:<p className={styles.note}>ابتدا پرسنل و طرح‌های مجاز سازمان را ثبت کنید.</p>}</section>
  <section className={styles.surface}><div className={styles.sectionHeading}><h2>طرح‌های تخصیص‌یافته</h2></div><div className={styles.tableWrap}><table className={styles.table}><thead><tr><th>پرسنل</th><th>طرح و بانک</th><th>سهم سازمان</th><th>سهم فرد</th><th>عملیات</th></tr></thead><tbody>
  {data.assignments.filter(a=>!q.member||a.rosterId===q.member).map(a=>{const m=data.members.find(m=>m.id===a.rosterId),p=data.plans.find(p=>p.id===a.planVersionId);return <tr key={a.id}><td>{[m?.firstName,m?.lastName].filter(Boolean).join(" ")||"فرد معرفی‌شده"}</td><td>{p?p.bankName+" · "+p.title:"طرح نسخه قبلی"}</td><td>{(a.organizationShareBps/100).toLocaleString("fa-IR")}٪</td><td>{((10000-a.organizationShareBps)/100).toLocaleString("fa-IR")}٪</td><td><form action={url+"/actions"} method="post" className={styles.rosterRevoke}><input type="hidden" name="revoke" value={a.id}/><label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="yes" required/>تأیید لغو</label><button className={styles.rosterSecondary}>لغو تخصیص</button></form></td></tr>;})}
  {!data.assignments.filter(a=>!q.member||a.rosterId===q.member).length&&<tr><td colSpan={5}>هنوز تخصیصی ثبت نشده است.</td></tr>}</tbody></table></div></section>
 </OrganizationPortalFrame>;
}
