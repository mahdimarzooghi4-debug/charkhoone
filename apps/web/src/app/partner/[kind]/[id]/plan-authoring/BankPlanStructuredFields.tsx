"use client";
import {useState} from "react";
import {BANK_PLAN_GRADES,type BankPlanDetails,type BankPlanOrganization} from "@/lib/bankPlanAuthoring";
import {persianToIso} from "@/lib/persianCalendar";
import styles from "./page.module.css";

const ascii=(v:string)=>v.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
const fa=(v:string)=>v.replace(/[0-9]/g,c=>"۰۱۲۳۴۵۶۷۸۹"[Number(c)]);
const grouped=(v:string)=>v?BigInt(v).toLocaleString("fa-IR"):"";
function persianDate(iso:string){
 if(!iso)return "";
 const p=new Intl.DateTimeFormat("en-US-u-ca-persian",{year:"numeric",month:"2-digit",day:"2-digit",timeZone:"UTC",numberingSystem:"latn"}).formatToParts(new Date(iso+"T00:00:00Z"));
 return fa(["year","month","day"].map(k=>p.find(x=>x.type===k)?.value??"").join("/"));
}
function toIso(value:string){
 const m=/^(\d{4})\/(\d{1,2})\/(\d{1,2})$/.exec(ascii(value));
 return m?persianToIso(Number(m[1]),Number(m[2]),Number(m[3])):"";
}
function DateField({label,name,initial}:{label:string;name:string;initial:string}){
 const [value,setValue]=useState(persianDate(initial)); const iso=toIso(value);
 return <label>{label} <span className={styles.required}>*</span><input aria-label={label} type="text" inputMode="numeric" placeholder="۱۴۰۵/۱۰/۰۱" value={value}
   required onChange={e=>{const next=fa(ascii(e.target.value));setValue(next);e.target.setCustomValidity(!next||toIso(next)?"":"تاریخ شمسی معتبر وارد کنید.");}}/>
   <input type="hidden" name={name} value={iso}/></label>;
}
function Money({label,name,initial}:{label:string;name:string;initial:string}){
 const [value,setValue]=useState(initial);
 return <label>{label} <span className={styles.required}>*</span><span className={styles.unitInput}><input name={name} inputMode="numeric" required value={grouped(value)}
  onChange={e=>{const next=ascii(e.target.value).replace(/[٬,]/g,"");if(/^\d{0,18}$/.test(next))setValue(next);}} placeholder="مبلغ به تومان"/><span>تومان</span></span></label>;
}
export default function BankPlanStructuredFields({details,organizations,title,terms}:{details:BankPlanDetails|null;organizations:BankPlanOrganization[];title:string;terms:string}){
 const [scope,setScope]=useState<"Public"|"Organizational">(details?.scope??"Public");
 const [term,setTerm]=useState(fa(String(details?.termMonths??12)));
 const [rate,setRate]=useState(fa(details?.annualRatePercent??""));
 const allowedGrades=details?.grades??BANK_PLAN_GRADES;
 return <div className={styles.fields}>
  <input type="hidden" name="detailsVersion" value="1"/>
  <section className={styles.fieldGroup}><header><span>۱</span><div><h3>مشخصات طرح</h3><p>نوع طرح و زمان پذیرش</p></div></header>
   <div className={styles.fieldGrid}><label className={styles.fieldWide}>نام طرح <span className={styles.required}>*</span><input name="title" defaultValue={title} required maxLength={120} placeholder="عنوان رسمی طرح بانک"/></label>
    <label>نوع طرح <span className={styles.required}>*</span><select name="scope" value={scope} onChange={e=>setScope(e.target.value==="Organizational"?"Organizational":"Public")}><option value="Public">عمومی</option><option value="Organizational">اختصاصی سازمانی</option></select></label>
    {scope==="Organizational"&&<fieldset className={styles.organizationChoices}><legend>سازمان‌های مشمول <span className={styles.required}>*</span></legend>
      {organizations.length===0?<p className={styles.helper}>سازمانی برای انتخاب ثبت نشده است.</p>:organizations.map(o=><label key={o.id}><input type="checkbox" name="organizationId" value={o.id} defaultChecked={details?.organizationIds.includes(o.id)??false}/>{o.name}</label>)}
    </fieldset>}
    <DateField label="تاریخ شروع پذیرش" name="startsOn" initial={details?.startsOn??""}/>
    <DateField label="تاریخ پایان پذیرش" name="endsOn" initial={details?.endsOn??""}/>
    <label>مدت تأمین مالی <span className={styles.required}>*</span><span className={styles.unitInput}><input name="termMonths" inputMode="numeric" value={term} required onChange={e=>{const v=ascii(e.target.value);if(/^\d{0,3}$/.test(v))setTerm(fa(v));}}/><span>ماه</span></span></label>
   </div>
  </section>
  <section className={styles.fieldGroup}><header><span>۲</span><div><h3>شرایط مالی</h3><p>نرخ سود سالانه و مبالغ به تومان</p></div></header>
   <div className={styles.fieldGrid}>
    <label>نرخ سود سالانه بانک <span className={styles.required}>*</span><span className={styles.unitInput}><input name="annualRatePercent" inputMode="decimal" value={rate} required placeholder="۲۳" onChange={e=>{const v=ascii(e.target.value).replace("٫",".");if(/^\d{0,3}(?:\.\d{0,4})?$/.test(v))setRate(fa(v));}}/><span>درصد</span></span></label>
    <Money label="حداقل مبلغ تأمین مالی" name="minFinanceToman" initial={details?.minFinanceToman??""}/>
    <Money label="حداکثر مبلغ تأمین مالی" name="maxFinanceToman" initial={details?.maxFinanceToman??""}/>
    <Money label="سقف کل منابع طرح" name="totalResourcesToman" initial={details?.totalResourcesToman??""}/>
   </div>
  </section>
  <section className={styles.fieldGroup}><header><span>۳</span><div><h3>شرایط پذیرش</h3><p>رتبه‌های اعتباری مجاز و شرایط تکمیلی</p></div></header>
   <fieldset className={styles.gradeChoices}><legend>رتبه‌های اعتباری مجاز <span className={styles.required}>*</span></legend>
    {BANK_PLAN_GRADES.map(grade=><label key={grade}><input type="checkbox" name="grade" value={grade} defaultChecked={allowedGrades.includes(grade)}/><span dir="ltr">{fa(grade)}</span></label>)}
   </fieldset>
   <label>شرایط و توضیحات تکمیلی <span className={styles.required}>*</span><textarea name="interestTerms" defaultValue={terms} required maxLength={500} rows={3} placeholder="شرایط تکمیلی بانک برای متقاضی"/></label>
  </section>
 </div>;
}
