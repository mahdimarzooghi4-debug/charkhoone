"use client";
import { useActionState } from "react";
import { saveAccountNationalId } from "./actions";
import type { CustomerNationalIdProfile } from "@/lib/customerNationalIdData";
import styles from "@/app/user/account/page.module.css";
const fa=(value:string)=>value.replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)]);
export function AccountNationalIdForm({profile}:{profile:CustomerNationalIdProfile|null}){
  const [state,action,pending]=useActionState(saveAccountNationalId,{message:"",ok:false});
  return <form action={action} className={styles.liveNameForm}>
    <label htmlFor="nationalId">کد ملی</label>
    {profile?.saved&&<div className={styles.liveIdBadge}><bdi dir="ltr">{fa(profile.nationalIdMasked??"")}</bdi><span>{profile.verified?"تأیید شده":"هنوز تأیید نشده"}</span></div>}
    <input id="nationalId" name="nationalId" className={styles.liveNameInput} type="password" inputMode="numeric" autoComplete="off" placeholder="کد ملی ده رقمی" minLength={10} maxLength={10} required />
    <button className={styles.liveSaveButton} disabled={pending||!profile?.canSave}>{pending?"در حال ذخیره…":"ذخیره کد ملی"}</button>
    {!profile?.canSave&&<p className={styles.hint}>امکان ثبت کد ملی در حال حاضر فراهم نیست.</p>}
    {state.message&&<p role={state.ok?"status":"alert"}>{state.message}</p>}
    <p className={styles.hint}>ثبت کد ملی به معنای تأیید هویت نیست.</p>
  </form>;
}
