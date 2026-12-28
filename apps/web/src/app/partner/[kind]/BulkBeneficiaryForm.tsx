"use client";
import {useState,useMemo} from "react";
import {parseBulkBeneficiaries} from "@/lib/organizationBeneficiaryRoster";
import styles from "./organization-product.module.css";

export function BulkBeneficiaryForm({action}:{action:string}){
 const [raw,setRaw]=useState("");const [fileError,setFileError]=useState(false);const [fileName,setFileName]=useState("");
 const parsed=useMemo(()=>parseBulkBeneficiaries(raw),[raw]);
 const valid=parsed.members.length>0&&parsed.invalidRows.length===0&&!parsed.tooMany&&!fileError;
 const fa=(n:number)=>n.toLocaleString("fa-IR");
 return <form className={styles.bulkRosterForm} method="post" action={action}>
   <input type="hidden" name="action" value="bulk"/>
   <p className={styles.note}>چهار ستون «نام، نام خانوادگی، کد ملی، موبایل» را از اکسل کپی کنید یا فایل CSV با همین ترتیب انتخاب کنید. صفرهای ابتدای کد ملی و موبایل را حفظ کنید؛ هر بار حداکثر ۵۰۰ نفر.</p>
   <div className={styles.bulkInputGrid}><label className={styles.bulkUpload}><span className={styles.bulkUploadIcon} aria-hidden="true">↑</span><strong>بارگذاری فایل CSV</strong><small>فایل چهارستونی اکسل را به صورت CSV انتخاب کنید.</small><span className={styles.bulkFileButton}>انتخاب فایل</span><span className={styles.bulkFileName}>{fileName||"فایلی انتخاب نشده است"}</span><input aria-label="انتخاب فایل CSV" type="file" accept=".csv,.txt,text/csv,text/plain" onChange={async e=>{
     const file=e.currentTarget.files?.[0];if(!file)return;setFileName(file.name);
     if(file.size>200000||!/\.(csv|txt)$/i.test(file.name)){setFileError(true);return;}
     try{setRaw(await file.text());setFileError(false);}catch{setFileError(true);}
   }}/></label>
   <label className={styles.bulkText}>یا فهرست را اینجا جای‌گذاری کنید<textarea name="nationalIds" value={raw} onChange={e=>{setRaw(e.target.value);setFileError(false);}} maxLength={100000} rows={5} required dir="rtl" autoComplete="off" spellCheck={false} placeholder="نام، نام خانوادگی، کد ملی، موبایل؛ هر نفر یک خط"/></label></div>
   {fileError&&<p role="alert">فایل معتبر نیست. فایل CSV چهارستونی با حجم مجاز انتخاب کنید.</p>}
   {parsed.tooMany&&<p role="alert">حداکثر ۵۰۰ ردیف را در هر نوبت وارد کنید.</p>}
   {parsed.invalidRows.length>0&&<p role="alert">ردیف نامعتبر یا اطلاعات متعارض برای کد ملی تکراری: {parsed.invalidRows.slice(0,15).map(fa).join("، ")}{parsed.invalidRows.length>15?" و موارد دیگر":""}. پیش از ثبت همه را اصلاح کنید.</p>}
   <div className={styles.bulkFooter}><p className={styles.bulkStatus} role="status"><span>افراد معتبر <strong>{fa(parsed.members.length)}</strong></span><span>تکراری <strong>{fa(parsed.duplicateCount)}</strong></span></p>
   <label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="true" required/> معرفی این افراد برای طرح‌های همین سازمان را تأیید می‌کنم.</label>
   <button className={styles.rosterPrimary} type="submit" disabled={!valid}>ثبت گروهی</button></div>
 </form>;
}
