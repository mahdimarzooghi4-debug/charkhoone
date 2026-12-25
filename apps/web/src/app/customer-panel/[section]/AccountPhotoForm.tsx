"use client";
import { useActionState } from "react";
import { saveAccountPhoto } from "./actions";
import styles from "@/app/user/account/page.module.css";
export function AccountPhotoForm({hasPhoto}:{hasPhoto:boolean}){
  const [state,action,pending]=useActionState(saveAccountPhoto,{message:"",ok:false});
  return <form action={action} className={styles.liveNameForm}>
    <label htmlFor="account-photo">عکس پروفایل</label>
    <input id="account-photo" name="photo" type="file" accept="image/jpeg,image/png,image/webp" className={styles.livePhotoInput} disabled={pending}/>
    <p className={styles.hint}>JPEG، PNG یا WebP، حداکثر ۵۰۰ کیلوبایت</p>
    <div className={styles.livePhotoActions}>
      <button name="operation" value="upload" className={styles.liveSaveButton} disabled={pending}>ذخیره تصویر</button>
      {hasPhoto&&<button name="operation" value="remove" className={styles.livePhotoRemove} disabled={pending}>حذف تصویر</button>}
    </div>
    {state.message&&<p role={state.ok?"status":"alert"}>{state.message}</p>}
  </form>;
}
