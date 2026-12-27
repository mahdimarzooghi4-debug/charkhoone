"use client";
import {useActionState} from "react";
import {previewOrganizationLink,consentOrganizationLink,revokeOrganizationLink} from "./organizationLinkActions";
import type {AccountLink} from "@/lib/customerOrganizationLinks";
import styles from "@/app/user/account/page.module.css";
export function AccountOrganizationLinks({links}:{links:AccountLink[]}){
 const [preview,check,checking]=useActionState(previewOrganizationLink,{preview:null,message:""});
 const [result,confirm,confirming]=useActionState(consentOrganizationLink,{ok:false,message:""});
 const [revoked,revoke,revoking]=useActionState(revokeOrganizationLink,{ok:false,message:""});
 return <section className={styles.card}>
  <h2>ارتباط حساب با سازمان</h2>
  <p className={styles.hint}>اگر سازمان شما را معرفی کرده، با کد همکاری همان سازمان و پس از تأیید هویت می‌توانید اجازه نمایش ارتباط حساب خود را بدهید. این اجازه، اطلاعات قرارداد یا پرداخت شما را در اختیار سازمان قرار نمی‌دهد.</p>
  <form action={check} className={styles.liveNameForm}>
   <label htmlFor="organizationCode">کد همکاری سازمان</label>
   <input id="organizationCode" name="organizationCode" className={styles.liveNameInput} type="text" inputMode="numeric" autoComplete="off" dir="ltr" maxLength={10} required/>
   <button className={styles.liveSaveButton} disabled={checking}>{checking?"در حال بررسی…":"بررسی معرفی"}</button>
   {preview.message&&<p role="status">{preview.message}</p>}
  </form>
  {preview.preview&&<form action={confirm} className={styles.liveNameForm}>
   <p>سازمان: <strong>{preview.preview.organizationName}</strong></p><p className={styles.hint}>تنها وضعیت ارتباط تأییدشده حساب شما در فهرست افراد معرفی‌شده همین سازمان نمایش داده می‌شود.</p>
   <input type="hidden" name="organizationId" value={preview.preview.organizationId}/><input type="hidden" name="organizationCode" value={preview.preview.organizationCode}/>
   <label><input type="checkbox" name="confirm" value="yes" required/> با نمایش ارتباط حساب خود به همین سازمان موافقم.</label>
   <button className={styles.liveSaveButton} disabled={confirming}>{confirming?"در حال ثبت…":"تأیید ارتباط"}</button>
   {result.message&&<p role={result.ok?"status":"alert"}>{result.message}</p>}
  </form>}
  {links.length>0&&<div className={styles.settingsList}><h3>رضایت‌های ثبت‌شده</h3>
   {links.map(x=><form key={x.id} action={revoke} className={styles.liveNameForm}>
     <strong>{x.organizationName}</strong><span>{x.current?"ارتباط تأییدشده":"نیازمند تأیید مجدد"}</span>
     <input type="hidden" name="consentId" value={x.id}/><label><input type="checkbox" name="confirm" value="yes" required/> لغو رضایت نمایش ارتباط این سازمان</label>
     <button className={styles.liveSaveButton} disabled={revoking}>لغو ارتباط</button>
   </form>)}{revoked.message&&<p role={revoked.ok?"status":"alert"}>{revoked.message}</p>}
  </div>}
 </section>;
}
