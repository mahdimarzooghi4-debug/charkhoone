"use client";
import {useActionState} from "react";
import {captureOrganizationCase,withdrawOrganizationCase,bindCanonicalOrganizationCase} from "./organizationCaseConsentActions";
import {organizationCaseStateLabel,shareLabel,type CustomerCaseView,type CaseChoice} from "@/lib/organizationCaseConsentData";
import styles from "@/app/user/contracts/page.module.css";
import ui from "./LivePanel.module.css";
const n=(v:number)=>v.toLocaleString("fa-IR");
const money=(v:string)=>BigInt(v).toLocaleString("fa-IR")+" تومان";
function Choice({choice,applicationId}:{choice:CaseChoice;applicationId:string}){
 const [result,action,pending]=useActionState(captureOrganizationCase,{ok:false,message:""});
 const t=choice.details;
 return <article className={styles.contractCard}>
  <h3>{choice.title}</h3><p>{choice.organizationName} · {choice.bankName}</p>
  <p>{choice.interestTerms}</p><p>مدت: {n(choice.termMonths)} ماه · نرخ سالانه: {Number(t.annualRatePercent).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</p>
  <p>حداقل: {money(t.minFinanceToman)} · حداکثر: {money(t.maxFinanceToman)}</p><p>منابع اعلام‌شده: {money(t.totalResourcesToman)} · رتبه‌های مجاز: {t.grades.join("، ")}</p>
  <p>بازه طرح: {new Date(t.startsOn+"T12:00:00Z").toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})} تا {new Date(t.endsOn+"T12:00:00Z").toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})}</p>
  <p>سهم پرداخت سازمان: <strong>{shareLabel(choice.organizationShareBps)}</strong> · سهم مستأجر: <strong>{shareLabel(choice.tenantShareBps)}</strong></p>
  <form action={action}>
   <input type="hidden" name="applicationId" value={applicationId}/><input type="hidden" name="acceptanceId" value={choice.acceptanceId}/><input type="hidden" name="organizationId" value={choice.organizationId}/><input type="hidden" name="planVersionId" value={choice.planVersionId}/><input type="hidden" name="organizationShareBps" value={choice.organizationShareBps}/>
   <label style={{display:"flex",alignItems:"center",gap:8}}><input style={{width:18,height:18,minHeight:18}} type="checkbox" name="confirm" value="yes" required/> شرایط و سهم پرداخت این طرح را می‌پذیرم و اجازه می‌دهم همین سازمان وضعیت این درخواست را مشاهده کند.</label>
   <button className={ui.primary} disabled={pending}>{pending?"در حال ثبت…":"ثبت درخواست طرح سازمانی"}</button>
   {result.message&&<p role={result.ok?"status":"alert"}>{result.message}</p>}
  </form>
 </article>;
}
export function OrganizationCaseConsentForm({data,allowCanonicalSelection=false}:{data:CustomerCaseView;allowCanonicalSelection?:boolean}){
 const [result,withdraw,pending]=useActionState(withdrawOrganizationCase,{ok:false,message:""});
 const [bound,bind,binding]=useActionState(bindCanonicalOrganizationCase,{ok:false,message:""});
 const row=data.current;
 if(row)return <section className={styles.contractCard}>
  <h2>درخواست طرح سازمانی ثبت‌شده</h2><p>{row.organizationName} · {row.title} · {row.bankName}</p>
  <p>سهم سازمان: <strong>{shareLabel(row.organizationShareBps)}</strong> · سهم مستأجر: <strong>{shareLabel(row.tenantShareBps)}</strong></p>
  <p role="status">{organizationCaseStateLabel(row.caseState)}. این ثبت به معنای تأیید وام یا پرداخت نیست.</p>
  {allowCanonicalSelection&&row.canBind===true&&row.canWithdraw&&row.caseState==="AwaitingStructuredProcessing"&&<form action={bind}>
   <input type="hidden" name="applicationId" value={data.applicationId}/><input type="hidden" name="selectionId" value={row.id}/>
   <label style={{display:"flex",alignItems:"center",gap:8}}><input type="checkbox" name="confirm" value="yes" required/> انتخاب نهایی همین طرح و سهم توافق‌شده را برای همین پرونده تأیید می‌کنم. این انتخاب تأیید وام یا پرداخت نیست.</label>
   <button className={ui.primary} disabled={binding||pending}>{binding?"در حال ثبت…":"انتخاب نهایی طرح سازمانی"}</button>
   {bound.message&&<p role={bound.ok?"status":"alert"}>{bound.message}</p>}
  </form>}
  {row.canWithdraw&&<form action={withdraw}><input type="hidden" name="applicationId" value={data.applicationId}/><input type="hidden" name="selectionId" value={row.id}/>
   <label style={{display:"flex",alignItems:"center",gap:8}}><input type="checkbox" name="confirm" value="yes" required/> لغو این درخواست سازمانی را تأیید می‌کنم.</label>
   <button className={ui.secondary} disabled={pending||binding}>{pending?"در حال لغو…":"لغو درخواست سازمانی"}</button>
   {result.message&&<p role={result.ok?"status":"alert"}>{result.message}</p>}
  </form>}
 </section>;
 if(data.choices.length===0)return <aside className={ui.notice}>در حال حاضر طرح سازمانی قابل ثبت برای این حساب وجود ندارد. ارتباط حساب و معرفی خود را از بخش حساب کاربری بررسی کنید.</aside>;
 return <section className={styles.contractList}><h2>طرح‌های سازمانی</h2><p className={ui.notice}>ثبت این درخواست، سهم توافق‌شده را برای همین پرونده حفظ می‌کند. بررسی وام، ظرفیت و پرداخت به مسیر تأمین مالی بعدی وابسته است. لغو رضایت ارتباط حساب، درخواست ثبت‌شده را به‌تنهایی لغو نمی‌کند.</p>{data.choices.map(choice=><Choice key={choice.acceptanceId} choice={choice} applicationId={data.applicationId}/>)}</section>;
}
