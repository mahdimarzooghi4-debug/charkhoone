"use client";
import {useEffect,useState,type FormEvent} from "react";
import {grades,normalizePersian,rialFromToman,formatToman,parseFinancingEstimate,type FinancingEstimate,type Grade} from "@/lib/financingEstimate";
import styles from "./page.module.css";
import live from "./LiveFinancingEstimate.module.css";
type Policy={minDepositRial:number;maxDepositRial:number;minRentRial:number;maxRentRial:number;conversionRatio:number};
const validPolicy=(p:Policy)=>p&&[p.minDepositRial,p.maxDepositRial,p.minRentRial,p.maxRentRial].every(x=>Number.isSafeInteger(x)&&x>=0&&x<=1e15)&&p.minDepositRial<=p.maxDepositRial&&p.minRentRial<=p.maxRentRial&&Number.isFinite(p.conversionRatio)&&p.conversionRatio>=.000001&&p.conversionRatio<=1;
const percent=(x:number)=>x.toLocaleString("fa-IR",{maximumFractionDigits:4})+"٪";
const fancyInput=(s:string)=>{const raw=normalizePersian(s);return /^\d{1,15}$/.test(raw)?BigInt(raw).toLocaleString("fa-IR"):s;};
function Metric({label,amount,emphasis=false}:{label:string;amount:string;emphasis?:boolean}){return <div className={`${live.metric} ${emphasis?live.highlight:""}`}><span>{label}</span><strong>{formatToman(amount)}</strong></div>;}
export default function LiveFinancingEstimate(){
 const [policy,setPolicy]=useState<Policy|null>(null),[cash,setCash]=useState(""),[rent,setRent]=useState(""),[grade,setGrade]=useState<Grade>("C3"),[rate,setRate]=useState("۲۳"),[quote,setQuote]=useState<FinancingEstimate|null>(null),[busy,setBusy]=useState(false),[loading,setLoading]=useState(true),[error,setError]=useState(""),[reload,setReload]=useState(0);
 const reset=()=>{setQuote(null);setError("");};
 useEffect(()=>{const c=new AbortController();setPolicy(null);setQuote(null);setLoading(true);setError("");fetch("/api/v1/public/calculator-policy",{cache:"no-store",signal:c.signal,redirect:"error"}).then(async r=>{if(!r.ok)throw Error();const v=await r.json();if(!validPolicy(v.value))throw Error();if(!c.signal.aborted)setPolicy(v.value);}).catch(()=>{if(!c.signal.aborted)setError("تنظیمات ماشین‌حساب در دسترس نیست.");}).finally(()=>{if(!c.signal.aborted)setLoading(false);});return()=>c.abort();},[reload]);
 async function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();if(!policy||busy)return;reset();const c=rialFromToman(cash),r=rialFromToman(rent),a=normalizePersian(rate);if(c===null||r===null||Number(c)<policy.minDepositRial||Number(c)>policy.maxDepositRial||Number(r)<policy.minRentRial||Number(r)>policy.maxRentRial||!/^\d{1,3}(\.\d{1,4})?$/.test(a)||Number(a)>100){setError("مبالغ یا نرخ در محدوده مجاز نیستند.");return;}
  const expected={cashDepositRial:c,monthlyRentRial:r,creditSubGrade:grade,annualInterestPercent:a};setBusy(true);
  try {const response=await fetch("/api/v1/public/calculator/financing?"+new URLSearchParams(expected),{cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});if(!response.ok)throw Error();const result=parseFinancingEstimate(await response.json(),expected);if(!result)throw Error();setQuote(result);}
  catch{setError("محاسبه انجام نشد. تنظیمات را دوباره دریافت کنید و تلاش کنید.");}finally{setBusy(false);}
 }
 return <><div className={live.grid}>
  <section className={live.card}><div className={live.heading}><h2>اطلاعات قرارداد</h2><p>مبلغ رهن و اجاره، رتبه و نرخ فرضی را وارد کنید.</p></div>
   {loading&&<p role="status">در حال دریافت تنظیمات…</p>}
   {policy&&<form className={live.form} onSubmit={submit}>
    <p className={live.notice}>ضریب تبدیل جاری: {percent(policy.conversionRatio*100)}</p>
    <label htmlFor="deposit">رهن نقدی (تومان)<input id="deposit" inputMode="numeric" value={cash} onChange={e=>{setCash(fancyInput(e.target.value));reset();}} required disabled={busy}/><small>از {formatToman(String(policy.minDepositRial))} تا {formatToman(String(policy.maxDepositRial))}</small></label>
    <label htmlFor="monthly-rent">اجاره ماهانه (تومان)<input id="monthly-rent" inputMode="numeric" value={rent} onChange={e=>{setRent(fancyInput(e.target.value));reset();}} required disabled={busy}/><small>از {formatToman(String(policy.minRentRial))} تا {formatToman(String(policy.maxRentRial))}</small></label>
    <label htmlFor="grade">رتبه اعتباری فرضی (خوداظهاری)<select id="grade" value={grade} onChange={e=>{setGrade(e.target.value as Grade);reset();}} disabled={busy}>{grades.map(g=><option key={g} value={g}>{g}</option>)}</select><small>انتخاب دستی برای برآورد؛ استعلام انجام نمی‌شود.</small></label>
    <label htmlFor="annual-rate">نرخ سود سالانه بانک (درصد)<input id="annual-rate" inputMode="decimal" value={rate} onChange={e=>{setRate(e.target.value);reset();}} required disabled={busy}/><small>۲۳٪ نرخ نمونه است؛ نرخ قطعی و شرایط اصل وام را بانک تعیین می‌کند.</small></label>
    <button className={live.primary} disabled={busy} type="submit">{busy?"در حال محاسبه…":"محاسبه کامل"}</button>
   </form>}
   {error&&<p className={live.error} role="alert">{error}</p>}
   {!loading&&<button className={live.secondary} disabled={busy} onClick={()=>setReload(n=>n+1)}>دریافت مجدد تنظیمات</button>}
  </section>
  <section className={live.card} aria-live="polite"><div className={live.heading}><h2>برآورد شرایط تأمین مالی</h2><p>سقف بر اساس رتبه، نه مبلغ مصوب بانک.</p></div>
    {quote?<><div className={live.hero}><span>تأمین مالی بر اساس رتبه {quote.creditSubGrade} · {percent(Number(quote.gradeRatio)*100)}</span><strong>{formatToman(quote.estimatedLoanRial)}</strong><div className={live.track}><i style={{width:`${Number(BigInt(quote.estimatedLoanRial)*10000n/(BigInt(quote.maximumGradeLoanRial)||1n))/100}%`}}/></div><div className={live.range}><small>حداقل ۳۰٪: {formatToman(quote.minimumGradeLoanRial)}</small><small>حداکثر ۵۵٪: {formatToman(quote.maximumGradeLoanRial)}</small></div></div><div className={live.metrics}><Metric label="رهن کامل معادل" amount={quote.fullDepositRial}/><Metric label="آورده مستأجر" amount={quote.tenantContributionRial} emphasis/><Metric label="معادل رهن اجاره" amount={quote.rentEquivalentRial}/><Metric label="پرداختی ماهانه مستأجر (فقط سود)" amount={quote.monthlyInterestRial}/></div><p className={live.notice}>ضریب اعمال‌شده: {percent(Number(quote.conversionRatio)*100)} · مدت مدل: {quote.termMonths.toLocaleString("fa-IR")} ماه</p></>:<div className={live.empty}><img src="/brand/dashboard-calculator.svg" alt=""/><strong>ابتدا اطلاعات قرارداد را وارد کنید.</strong><p>نتیجه بر اساس تنظیمات جاری و فرض‌های انتخابی شما نمایش داده می‌شود.</p></div>}
  </section>
 </div>
 {quote&&<div className={live.grid}><section className={live.card}><h2>مقایسه پرداختی مستأجر</h2><div className={live.metrics}><Metric label="اجاره فعلی ماهانه" amount={quote.monthlyRentRial}/><Metric label="سود ماهانه بانک" amount={quote.monthlyInterestRial}/><Metric label={BigInt(quote.monthlyDifferenceRial)>=0n?"کاهش پرداختی ماهانه":"افزایش پرداختی ماهانه"} amount={quote.monthlyDifferenceRial.replace("-","")} emphasis/><Metric label="مجموع سود ۱۲ ماه" amount={quote.twelveMonthInterestRial}/></div><p className={live.notice}>اصل وام در پرداخت ماهانه محاسبه نشده است. اصل وام و نحوه بازپرداخت باید در قرارداد بانک مشخص شود.</p></section>
 <section className={live.card}><h2>برآورد دریافتی ماهانه مالک</h2><div className={live.metrics}><Metric label="ناخالص دریافتی" amount={quote.ownerGrossRial}/><Metric label="کارمزد خدمات (۰٫۵٪)" amount={quote.ownerFeeRial}/><Metric label="خالص دریافتی مالک" amount={quote.ownerNetRial} emphasis/></div><p className={live.notice}>دریافتی مالک مستقل از سود بانکی مستأجر است؛ این برآورد مالی نه پرداخت است و نه تسویه تأییدشده.</p></section></div>}
 <section className={live.card}><h2>مبنای محاسبه</h2><p>رهن کامل معادل = رهن نقدی + اجاره ماهانه ÷ ضریب تبدیل. تأمین مالی = رهن کامل × نسبت رتبه اعتباری؛ آورده مستأجر = رهن کامل − تأمین مالی. سود ماهانه = تأمین مالی × نرخ سالانه (درصد) ÷ ۱۰۰ ÷ ۱۲. دریافتی مالک = رهن کامل × ضریب تبدیل − کارمزد ۰٫۵٪. همه مبالغ در بک‌اند تا ریال کامل به پایین گرد می‌شوند.</p><p className={live.notice}>این محاسبه رایگان و صرفاً برآورد است. هیچ رتبه اعتباری، مبلغ مصوب بانکی، درخواست تسهیلات، پرداخت یا تسویه ایجاد نمی‌شود.</p></section></>;
}
