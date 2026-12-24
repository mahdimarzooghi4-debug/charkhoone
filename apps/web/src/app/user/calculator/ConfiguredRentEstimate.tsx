"use client";
import { useEffect, useState, type FormEvent } from "react";
import styles from "./page.module.css";

type Policy = { minDepositRial: number; maxDepositRial: number; minRentRial: number; maxRentRial: number; conversionRatio: number };
type Quote = { fullDepositRial: string; conversionRatio: string };
const normalize = (value: string) => value.replace(/[۰-۹]/g,d=>String("۰۱۲۳۴۵۶۷۸۹".indexOf(d))).replace(/[٠-٩]/g,d=>String("٠١٢٣٤٥٦٧٨٩".indexOf(d))).replace(/[٬,\s]/g,"");
const money = (rial: number | string) => {
  // Keep the whole-rial result exact, even above JavaScript's safe integer range.
  const digits=String(rial);
  if(!/^\d+$/.test(digits))return "—";
  return BigInt(digits).toLocaleString("fa-IR")+" ریال";
};
const validPolicy = (p: Policy) => p && [p.minDepositRial,p.maxDepositRial,p.minRentRial,p.maxRentRial].every(n=>Number.isSafeInteger(n)&&n>=0&&n<=1e15)&&p.minDepositRial<=p.maxDepositRial&&p.minRentRial<=p.maxRentRial&&Number.isFinite(p.conversionRatio)&&p.conversionRatio>=0.000001&&p.conversionRatio<=1;

export function ConfiguredRentEstimate({unit="rial"}:{unit?:"rial"|"toman"}={}) {
  const unitLabel=unit==="toman"?"تومان":"ریال";
  const displayMoney=(rial:number|string)=>{
    if(unit==="rial")return money(rial);
    if(!/^\d+$/.test(String(rial)))return "—";
    const value=BigInt(rial), fraction=value%10n;
    return (value/10n).toLocaleString("fa-IR")+(fraction?"٫"+Number(fraction).toLocaleString("fa-IR"):"")+" تومان";
  };
  const [policy,setPolicy]=useState<Policy|null>(null);
  const [cash,setCash]=useState("");
  const [rent,setRent]=useState("");
  const [error,setError]=useState("");
  const [loading,setLoading]=useState(true);
  const [busy,setBusy]=useState(false);
  const [quote,setQuote]=useState<Quote|null>(null);
  const [reload,setReload]=useState(0);
  useEffect(()=>{
    const controller=new AbortController();
    setLoading(true);setPolicy(null);setQuote(null);setError("");
    fetch("/api/v1/public/calculator-policy",{cache:"no-store",signal:controller.signal,redirect:"error"})
      .then(async response=>{
        if(!response.ok)throw Error();
        const data=await response.json();
        if(!validPolicy(data.value))throw Error();
        if(!controller.signal.aborted)setPolicy(data.value);
      })
      .catch(()=>{if(!controller.signal.aborted)setError("دریافت تنظیمات ماشین‌حساب ممکن نیست.");})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false);});
    return ()=>controller.abort();
  },[reload]);

  async function submit(event:FormEvent<HTMLFormElement>){
    event.preventDefault();
    if(!policy||busy)return;
    setQuote(null);setError("");
    const rawC=normalize(cash),rawR=normalize(rent);
    if(!/^\d{1,16}$/.test(rawC)||!/^\d{1,16}$/.test(rawR)){setError("مبلغ‌ها باید عدد صحیح باشند.");return;}
    const c=unit==="toman"?(BigInt(rawC)*10n).toString():rawC,r=unit==="toman"?(BigInt(rawR)*10n).toString():rawR;
    if(!/^\d{1,16}$/.test(c)||!/^\d{1,16}$/.test(r)||Number(c)<policy.minDepositRial||Number(c)>policy.maxDepositRial||Number(r)<policy.minRentRial||Number(r)>policy.maxRentRial){
      setError("مبلغ‌ها باید عدد صحیح و در محدوده مجاز باشند.");return;
    }
    setBusy(true);
    try{
      const response=await fetch("/api/v1/public/calculator?"+new URLSearchParams({cashDepositRial:c,monthlyRentRial:r}),{cache:"no-store",redirect:"error",signal:AbortSignal.timeout(10000)});
      if(response.status===400){setError("مبالغ خارج از تنظیمات فعلی‌اند. تنظیمات را دوباره دریافت کنید.");return;}
      if(!response.ok)throw Error();
      const result:Quote=await response.json();
      if(typeof result.fullDepositRial!=="string"||!/^\d+$/.test(result.fullDepositRial)||typeof result.conversionRatio!=="string"||!Number.isFinite(Number(result.conversionRatio))||Number(result.conversionRatio)<=0)throw Error();
      setQuote(result);
    }catch{setError("محاسبه انجام نشد. دوباره تلاش کنید.");}
    finally{setBusy(false);}
  }
  return <section className={`${styles.resultsCard} ${unit==="toman"?styles.liveEstimate:""}`} dir="rtl" aria-label="برآورد براساس تنظیمات جاری">
    <div className={styles.cardHeader}><h2>برآورد رهن کامل براساس تنظیمات جاری</h2><p>مبلغ‌ها به {unitLabel} وارد می‌شوند. این برآورد به معنی تأیید وام نیست.</p></div>
    {loading&&<p role="status">در حال دریافت تنظیمات…</p>}
    {policy&&<form className={unit==="toman"?styles.liveEstimateForm:undefined} onSubmit={submit}>
      <p>ضریب تبدیل: {(policy.conversionRatio*100).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</p>
      <label className={styles.bankRateField}>رهن نقدی ({unitLabel})
        <input className={styles.numberInput} inputMode="numeric" value={cash} disabled={busy} onChange={event=>{setCash(event.target.value);setQuote(null);setError("");}} required />
        <small>از {displayMoney(policy.minDepositRial)} تا {displayMoney(policy.maxDepositRial)}</small>
      </label>
      <label className={styles.bankRateField}>اجاره ماهانه ({unitLabel})
        <input className={styles.numberInput} inputMode="numeric" value={rent} disabled={busy} onChange={event=>{setRent(event.target.value);setQuote(null);setError("");}} required />
        <small>از {displayMoney(policy.minRentRial)} تا {displayMoney(policy.maxRentRial)}</small>
      </label>
      <button className={styles.planLink} type="submit" disabled={busy}>{busy?"در حال محاسبه…":"محاسبه رهن کامل"}</button>
    </form>}
    {error&&<p role="alert">{error}</p>}
    {!loading&&<button className={unit==="toman"?styles.liveReload:undefined} type="button" disabled={busy} onClick={()=>setReload(n=>n+1)}>دریافت مجدد تنظیمات</button>}
    {quote&&<div className={styles.estimate} role="status"><span>رهن کامل معادل</span><strong>{displayMoney(quote.fullDepositRial)}</strong><small>ضریب اعمال‌شده: {(Number(quote.conversionRatio)*100).toLocaleString("fa-IR",{maximumFractionDigits:4})}٪</small></div>}
  </section>;
}
