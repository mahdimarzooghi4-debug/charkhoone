"use client";
import { useActionState } from "react";
import { saveAccountName } from "./actions";
import styles from "@/app/user/account/page.module.css";

export function AccountNameForm({ initialName }: { initialName: string }) {
  const [state, action, pending] = useActionState(saveAccountName, { message: "", ok: false });
  return <form action={action} className={styles.liveNameForm}>
    <label htmlFor="preferredName">نام و نام خانوادگی</label>
    <input id="preferredName" name="preferredName" className={styles.liveNameInput} placeholder="نام و نام خانوادگی" defaultValue={initialName} minLength={2} maxLength={120} required autoComplete="name" />
    <button className={styles.liveSaveButton} disabled={pending}>{pending ? "در حال ذخیره…" : "ذخیره نام"}</button>
    {state.message && <p role={state.ok ? "status" : "alert"}>{state.message}</p>}
  </form>;
}
