"use client";
import { useActionState } from "react";
import { recordFinalConfirmation } from "./actions";
import styles from "@/app/user/contracts/register/page.module.css";
export function FinalConfirmationForm({contractId,revision}:{contractId:string;revision:string}) {
  const [state,action,pending] = useActionState(recordFinalConfirmation,{ok:false,message:""});
  return <form action={action} className={styles.previewForm}>
    <input type="hidden" name="contractId" value={contractId}/>
    <input type="hidden" name="revision" value={revision}/>
    <label><input type="checkbox" name="confirm" value="yes" required /> شرایط و مبالغ نمایش‌داده‌شده قرارداد را بررسی و تأیید می‌کنم.</label>
    <button type="submit" className={styles.primaryAction} disabled={pending || state.ok}>{pending ? "در حال ثبت…" : "ثبت تأیید نهایی"}</button>
    {state.message && <p role={state.ok ? "status":"alert"}>{state.message}</p>}
  </form>;
}
