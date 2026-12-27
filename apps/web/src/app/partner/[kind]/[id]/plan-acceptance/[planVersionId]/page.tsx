import {randomUUID} from "node:crypto";
import Link from "next/link";
import {notFound} from "next/navigation";
import {BrandLogo} from "@/components/marketing/BrandLogo";
import {SidebarIcon,type SidebarIconName} from "@/components/organization/OrganizationSidebar";
import {isStaffNominationId} from "@/lib/partnerStaffNominations";
import {organizationManagerDisplayName,organizationIdentityName,faDisplay,planVersionDisplay} from "@/lib/organizationPresentation";
import {organizationContext} from "../../../organizationContext";
import {requestOrganizationPlanAcceptance} from "@/lib/organizationPlanAcceptance";
import PayerForm from "./PayerForm";
import styles from "./page.module.css";
import product from "../../../organization-product.module.css";
export const dynamic="force-dynamic";
const num=(v:number|bigint)=>v.toLocaleString("fa-IR");
const day=(v:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"medium",timeZone:"Asia/Tehran"}).format(new Date(v.length===10?v+"T00:00:00Z":v));
const money=(v:string)=>num(BigInt(v))+" تومان";
const pct=(bps:number)=>num(bps/100)+" درصد";
const mode=(bps:number)=>bps===0?"مستأجر":bps===10000?"سازمان":"مشترک";
const nav=[["overview","خانه","home"],["personnel","پرسنل","personnel"],["bank-plans","طرح‌های بانکی","plans"],["cases","پرونده‌ها","cases"],["payments","دریافت و پرداخت","payments"],["settings","تنظیمات","settings"]] as const;
export default async function Page({params,searchParams}:{params:Promise<{kind:string;id:string;planVersionId:string}>;searchParams:Promise<{result?:string}>}){
 const {kind,id,planVersionId}=await params;if(kind!=="organization"||!isStaffNominationId(id)||!isStaffNominationId(planVersionId))notFound();
 const context=await organizationContext(),view=await requestOrganizationPlanAcceptance(context,id,planVersionId);if(!view)notFound();
 const result=(await searchParams).result,base="/partner/organization/"+id,action=base+"/plan-acceptance/"+planVersionId+"/actions";
 const p=view.plan,d=p.details,manager=organizationManagerDisplayName(context.authorization);
 return <div dir="rtl" className={product.frame}><main className={product.main}>
  <header className={product.header}><div className={product.headerCopy}><p className={product.breadcrumb}>پنل سازمان / طرح‌های بانکی / پذیرش طرح</p><h1>پذیرش طرح بانکی</h1><p>بررسی شرایط طرح و تعیین سهم پرداخت سازمان</p></div><Link className={product.textLink} href={base+"/bank-plans"}>بازگشت به طرح‌ها ‹</Link></header>
  {result==="saved"?<p className={styles.success} role="status">عملیات با موفقیت ثبت شد.</p>:result==="error"?<p className={styles.error} role="alert">عملیات ثبت نشد. وضعیت طرح و اطلاعات واردشده را بررسی کنید.</p>:null}
  <section className={product.surface}><div className={product.sectionHeading}><h2>{faDisplay(p.title)}</h2><span className={product.statusPositive}>نسخه {planVersionDisplay(p.version)}</span></div>
   <div className={styles.grid}><div><small>بانک</small><strong>{faDisplay(p.bankName)}</strong></div><div><small>مدت تأمین مالی</small><strong>{num(p.termMonths)} ماه</strong></div>
    {d&&<><div><small>نرخ سود سالانه بانک</small><strong>{num(Number(d.annualRatePercent))} درصد</strong></div><div><small>حداقل تأمین مالی</small><strong>{money(d.minFinanceToman)}</strong></div><div><small>حداکثر تأمین مالی</small><strong>{money(d.maxFinanceToman)}</strong></div><div><small>سقف منابع طرح</small><strong>{money(d.totalResourcesToman)}</strong></div><div><small>شروع پذیرش</small><strong>{day(d.startsOn)}</strong></div><div><small>پایان پذیرش</small><strong>{day(d.endsOn)}</strong></div><div><small>رتبه‌های اعتباری مجاز</small><strong>{d.grades.map(faDisplay).join("، ")}</strong></div></>}
   </div><div className={styles.terms}><h3>شرایط تکمیلی</h3><p>{faDisplay(p.interestTerms)}</p></div>
  </section>
  <section className={product.surface}><div className={product.sectionHeading}><h2>سهم پرداخت ماهانه</h2>{view.active&&<span className={product.statusPositive}>پذیرفته شده</span>}</div>
   {view.active?<><div className={styles.grid}><div><small>روش پرداخت</small><strong>{mode(view.active.organizationShareBps)}</strong></div><div><small>سهم سازمان</small><strong>{pct(view.active.organizationShareBps)}</strong></div><div><small>سهم مستأجر</small><strong>{pct(10000-view.active.organizationShareBps)}</strong></div><div><small>تاریخ پذیرش</small><strong>{day(view.active.acceptedAtUtc)}</strong></div></div>
    <p className={styles.note}>لغو پذیرش، تنها درخواست‌های آینده را متوقف می‌کند؛ قراردادهای قبلی تغییر نمی‌کنند.</p><form action={action} method="post" className={styles.form}><input type="hidden" name="action" value="revoke"/><input type="hidden" name="id" value={view.active.id}/><label className={styles.confirm}><input type="checkbox" name="confirm" value="true" required/> لغو پذیرش برای درخواست‌های آینده را تأیید می‌کنم.</label><button type="submit" className={styles.secondary}>لغو پذیرش طرح</button></form></>:p.canAccept?<PayerForm id={randomUUID()} action={action}/>:<p className={styles.notice}>این نسخه در حال حاضر قابل پذیرش نیست.</p>}
  </section>
  {view.history.length>0&&<section className={product.surface}><div className={product.sectionHeading}><h2>سوابق پذیرش</h2></div><div className={product.tableWrap}><table className={product.table}><thead><tr><th>پذیرش</th><th>سهم سازمان</th><th>سهم مستأجر</th><th>تاریخ لغو</th></tr></thead><tbody>{view.history.map(a=><tr key={a.id}><td>{day(a.acceptedAtUtc)}</td><td>{pct(a.organizationShareBps)}</td><td>{pct(10000-a.organizationShareBps)}</td><td>{day(a.revokedAtUtc!)}</td></tr>)}</tbody></table></div>{view.hasMoreHistory&&<p className={styles.note}>۲۰ سابقه اخیر نمایش داده شده است.</p>}</section>}
 </main><aside className={product.sidebar} aria-label="ناوبری پنل سازمان"><div className={product.brand}><BrandLogo className={product.logo} source="landing"/><div className={product.identity}><strong>{organizationIdentityName(view.organizationName)}</strong>{manager&&<span className={product.managerName}>{manager}</span>}<span>مدیر سازمان</span></div></div><nav className={product.nav}>{nav.map(([key,label,icon])=><Link className={product.navLink+(key==="bank-plans"?" "+product.navActive:"")} href={base+"/"+key} key={key} aria-current={key==="bank-plans"?"page":undefined}><span>{label}</span><SidebarIcon name={icon as SidebarIconName}/></Link>)}</nav><a href="/organization-auth/sign_out?rd=/" className={product.logout}>خروج از حساب</a></aside></div>;
}
