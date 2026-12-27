import Link from "next/link";
import {notFound} from "next/navigation";
import {isStaffNominationId,isPartnerStaffKind,staffNominationPage} from "@/lib/partnerStaffNominations";
import {BankPortalFrame} from "../../BankPortalFrame";
import {OrganizationPortalFrame} from "../../OrganizationPanel";
import {scopedEmployeeRequest} from "../../scopedEmployeeApi";
import shell from "@/app/bank/panel.module.css";
import bankStyles from "../[section]/bank-read.module.css";
import orgStyles from "../../organization-product.module.css";

export const dynamic="force-dynamic";
export default async function ScopedPartnerEmployeePage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string;requestsPage?:string;casesPage?:string;rosterPage?:string;rosterResult?:string}>}){
 const {kind,id}=await params;if(!isPartnerStaffKind(kind)||!isStaffNominationId(id))notFound();
 const result=await scopedEmployeeRequest(kind,{type:"overview",partnerId:id});if(result?.type!=="overview")notFound();
 const name=result.data.name;const q=await searchParams;const page=staffNominationPage(q.page);
 const reply=await scopedEmployeeRequest(kind,{type:"plans",partnerId:id,page});
 const plans=reply?.type==="plans"?reply.data:null;
 const path="/partner/"+kind+"/"+id+"/employee";
 const styles=kind==="bank"?bankStyles:orgStyles;
 const planList=plans?<><h2>طرح‌های منتشرشده</h2>{plans.items.length?<div className={orgStyles.tableWrap}><table className={styles.table}><thead><tr><th>عنوان طرح</th><th>بانک</th><th>مدت (ماه)</th><th>شرایط</th></tr></thead><tbody>{plans.items.map(row=><tr key={row.id}><td>{row.title}</td><td>{row.bankName}</td><td>{row.termMonths.toLocaleString("fa-IR")}</td><td>{row.interestTerms}</td></tr>)}</tbody></table></div>:<p>طرحی ثبت نشده است.</p>}<nav aria-label="صفحه‌بندی طرح‌ها">{page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>} <span>صفحه {page.toLocaleString("fa-IR")}</span> {plans.hasMore&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد</Link>}</nav></>:<p>دسترسی مشاهده طرح‌ها در دسترس نیست.</p>;
 const extraTypes=kind==="bank"?["requests"] as const:["cases","roster"] as const;
 const extra=await Promise.all(extraTypes.map(async type=>({type,page:staffNominationPage(type==="requests"?q.requestsPage:type==="cases"?q.casesPage:q.rosterPage),reply:await scopedEmployeeRequest(kind,{type,partnerId:id,page:staffNominationPage(type==="requests"?q.requestsPage:type==="cases"?q.casesPage:q.rosterPage)})})));
 const statusLabels:Record<string,string>={BankApprovalPending:"در انتظار تایید بانک",FundingPending:"در انتظار تامین منابع",ApprovedFunded:"تامین منابع شده",ContractLinked:"قرارداد متصل",PlanBound:"طرح متصل",AwaitingStructuredProcessing:"در انتظار بررسی",ClosedUnbound:"خاتمه یافته"};
 const digits=(s:string)=>s.replace(/[0-9]/g,x=>"۰۱۲۳۴۵۶۷۸۹"[Number(x)]);
 const extraSections=extra.map(({type,page:current,reply})=>{
  if(!reply||reply.type!==type||(reply.type!=="requests"&&reply.type!=="cases"&&reply.type!=="roster"))return null;
  const pagination=<nav aria-label="صفحه‌بندی">{current>1&&<Link href={path+"?"+type+"Page="+(current-1)}>صفحه قبل</Link>} <span>صفحه {current.toLocaleString("fa-IR")}</span> {reply.data.hasMore&&current<10000&&<Link href={path+"?"+type+"Page="+(current+1)}>صفحه بعد</Link>}</nav>;
  if(reply.type==="roster")return <section key={type} className={orgStyles.surface}><h2>افراد مشمول سازمان</h2>{reply.data.items.length?<div className={orgStyles.tableWrap}><table className={orgStyles.table}><thead><tr><th>نام و نام خانوادگی</th><th>کد ملی</th><th>موبایل</th><th>تاریخ ثبت</th></tr></thead><tbody>{reply.data.items.map(r=><tr key={r.id}><td>{[r.firstName,r.lastName].filter(Boolean).join(" ")||"ثبت نشده"}</td><td>{digits(r.maskedNationalId)}</td><td>{r.maskedMobile?digits(r.maskedMobile):"ثبت نشده"}</td><td>{new Date(r.addedAtUtc).toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})}</td></tr>)}</tbody></table></div>:<p>فهرست خالی است.</p>}{pagination}</section>;
  if(reply.type==="requests"||reply.type==="cases")return <section key={type} className={kind==="bank"?bankStyles.surface:orgStyles.surface}><h2>{type==="requests"?"پرونده‌های ارجاع‌شده به بانک":"درخواست‌های سازمان"}</h2>{reply.data.items.length?<div className={orgStyles.tableWrap}><table className={styles.table}><thead><tr><th>طرح</th><th>نسخه</th><th>وضعیت</th><th>تاریخ</th></tr></thead><tbody>{reply.data.items.map(r=><tr key={r.id}><td>{r.title}</td><td>{r.version}</td><td>{statusLabels[r.status]??"نامشخص"}</td><td>{new Date(r.createdAtUtc).toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"})}</td></tr>)}</tbody></table></div>:<p>پرونده‌ای در دسترس نیست.</p>}{pagination}</section>;
  return null;
 });
 const registration=kind==="organization"?await scopedEmployeeRequest(kind,{type:"roster-register",partnerId:id,page:1}):null;
 const registrationPanel=registration?.type==="roster-register"?<section className={orgStyles.surface}>
   <h2>ثبت افراد مشمول</h2>
   {q.rosterResult==="saved"&&<p className={orgStyles.rosterSuccess} role="status">ثبت انجام شد.</p>}{q.rosterResult==="error"&&<p className={orgStyles.rosterError} role="alert">ثبت انجام نشد. اطلاعات و مجوز را بررسی کنید.</p>}
   <form className={orgStyles.evidenceForm} action={path+"/register"} method="post">
    <input type="hidden" name="action" value="add"/><label>نام <input name="firstName" required maxLength={80}/></label>
    <label>نام خانوادگی <input name="lastName" required maxLength={80}/></label>
    <label>کد ملی <input name="nationalId" required inputMode="numeric" maxLength={10} dir="ltr" autoComplete="off"/></label>
    <label>شماره موبایل <input name="mobile" required inputMode="numeric" maxLength={11} dir="ltr" autoComplete="off"/></label>
    <label className={orgStyles.rosterCheck}><input name="confirm" type="checkbox" value="true" required/>تأیید ثبت اطلاعات</label><button className={orgStyles.rosterPrimary} type="submit">ثبت فرد</button>
   </form>
   <form className={orgStyles.rosterForm} action={path+"/register"} method="post"><input type="hidden" name="action" value="bulk"/>
    <label>ثبت گروهی (نام، نام خانوادگی، کد ملی، شماره موبایل؛ هر فرد یک سطر)<textarea name="nationalIds" rows={6} required maxLength={100000}/></label>
    <label className={orgStyles.rosterCheck}><input name="confirm" type="checkbox" value="true" required/>تأیید ثبت گروهی</label><button className={orgStyles.rosterPrimary} type="submit">ثبت گروهی</button>
   </form>
 </section>:null;
 if(kind==="bank")return <BankPortalFrame id={id} bankName={name} section="employee" employee funding={false} allowLogout={process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true"}>
   <header className={shell.header+" "+bankStyles.productHeader}><div className={shell.headerCopy}><h1>خانه</h1><p>میزکار کارکنان بانک</p></div></header>
   <section className={bankStyles.surface}><h2>عضویت فعال بانک</h2><p>حساب شما برای همین بانک معرفی و تأیید شده است.</p>{planList}</section>{extraSections}
 </BankPortalFrame>;
 return <OrganizationPortalFrame id={id} name={name} section="employee" employee>
   <header className={orgStyles.header}><div className={orgStyles.headerCopy}><h1>خانه</h1><p>میزکار کارکنان سازمان</p></div></header>
   <section className={orgStyles.surface}><h2>عضویت فعال سازمان</h2><p>حساب شما برای همین سازمان معرفی و تأیید شده است.</p>{planList}</section>{extraSections}{registrationPanel}
 </OrganizationPortalFrame>;
}
