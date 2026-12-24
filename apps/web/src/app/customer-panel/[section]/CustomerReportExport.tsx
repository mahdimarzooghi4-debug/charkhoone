"use client";
import { useEffect,useState } from "react";
import { createPortal } from "react-dom";
import { createCustomerReportXlsx,reportDisclaimer,type CustomerReport } from "@/lib/customerReportXlsx";
import styles from "./CustomerReportExport.module.css";
export function CustomerReportExport({report}:{report:CustomerReport}) {
 const [mounted,setMounted]=useState(false),[stamp,setStamp]=useState(""),[error,setError]=useState("");
 function currentTime(){return new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"long",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date());}
 useEffect(()=>{setMounted(true);setStamp(currentTime());const reset=()=>{delete document.body.dataset.ckReportPrint;};window.addEventListener("afterprint",reset);return()=>{window.removeEventListener("afterprint",reset);reset();};},[]);
 function download(){setError("");try{const bytes=createCustomerReportXlsx(report,currentTime());const blob=new Blob([bytes],{type:"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"});const url=URL.createObjectURL(blob);const a=document.createElement("a");a.href=url;a.download=`charkhoone-${report.kind}-${new Date().toISOString().slice(0,10)}.xlsx`;a.click();setTimeout(()=>URL.revokeObjectURL(url),30_000);}catch{setError("ساخت خروجی ممکن نشد. دوباره تلاش کنید.");}}
 function print(){if(!mounted)return;document.body.dataset.ckReportPrint=report.kind;window.print();}
 return <><div className={styles.bar}><div className={styles.info}><strong>خروجی گزارش</strong><small>{report.scope} · {report.rows.length.toLocaleString("fa-IR")} ردیف</small></div><div className={styles.actions}><button type="button" className={styles.secondary} disabled={!mounted} onClick={print}>چاپ / ذخیره PDF</button><button type="button" className={styles.primary} onClick={download}>دریافت Excel</button></div>{error&&<p role="alert" className={styles.error}>{error}</p>}</div>
 {mounted&&createPortal(<div data-ck-report={report.kind} className={styles.printReport} dir="rtl"><header><img src="/brand/dashboard-logo.png" alt="چارخونه"/><div><h1>{report.title}</h1><p>{report.scope}</p><p>زمان مشاهده: {stamp}</p></div></header><table><thead><tr>{report.headers.map((h,i)=><th key={i}>{h}</th>)}</tr></thead><tbody>{report.rows.length?report.rows.map((row,i)=><tr key={i}>{row.map((v,j)=><td key={j} dir="auto">{v}</td>)}</tr>):<tr><td colSpan={report.headers.length}>در این محدوده سابقه‌ای ثبت نشده است.</td></tr>}</tbody></table><footer>{reportDisclaimer}</footer></div>,document.body)}</>;
}
