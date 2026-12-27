"use client";
import {useState} from "react";
import styles from "./page.module.css";
export default function PayerForm({id,action}:{id:string;action:string}){
 const [mode,setMode]=useState("Tenant"),[percent,setPercent]=useState("۵۰");
 return <form className={styles.form} action={action} method="post">
  <input type="hidden" name="action" value="accept"/><input type="hidden" name="id" value={id}/>
  <fieldset className={styles.choices}><legend>پرداخت ماهانه مستأجر بر عهده چه کسی است؟</legend>
   {[["Organization","سازمان","سازمان تمام مبلغ را می‌پردازد."],["Shared","مشترک","سازمان و مستأجر به نسبت انتخابی می‌پردازند."],["Tenant","مستأجر","مستأجر تمام مبلغ را می‌پردازد."]].map(([value,label,desc])=><label key={value} className={styles.choice}><input type="radio" name="mode" value={value} checked={mode===value} onChange={()=>setMode(value)}/><span><strong>{label}</strong><small>{desc}</small></span></label>)}
  </fieldset>
  {mode==="Shared"&&<label className={styles.percent}>سهم سازمان (درصد)<input required inputMode="decimal" name="percent" value={percent} onChange={e=>setPercent(e.target.value)} placeholder="۵۰"/><small>باقیمانده بر عهده مستأجر است.</small></label>}
  <p className={styles.note}>این انتخاب برای درخواست‌های آینده این نسخه ثبت می‌شود و قراردادهای قبلی را تغییر نمی‌دهد.</p>
  <label className={styles.confirm}><input type="checkbox" name="confirm" value="true" required/> شرایط همین نسخه و سهم پرداخت را تأیید می‌کنم.</label>
  <button type="submit" className={styles.primary}>پذیرش طرح</button>
 </form>
}
