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
export default async function ScopedPartnerEmployeePage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string}>}){
 const {kind,id}=await params;if(!isPartnerStaffKind(kind)||!isStaffNominationId(id))notFound();
 const result=await scopedEmployeeRequest(kind,{type:"overview",partnerId:id});if(result?.type!=="overview")notFound();
 const name=result.data.name;const page=staffNominationPage((await searchParams).page);
 const reply=await scopedEmployeeRequest(kind,{type:"plans",partnerId:id,page});
 const plans=reply?.type==="plans"?reply.data:null;
 const path="/partner/"+kind+"/"+id+"/employee";
 const styles=kind==="bank"?bankStyles:orgStyles;
 const planList=plans?<><h2>طرح‌های منتشرشده</h2>{plans.items.length?<div className={orgStyles.tableWrap}><table className={styles.table}><thead><tr><th>عنوان طرح</th><th>بانک</th><th>مدت (ماه)</th><th>شرایط</th></tr></thead><tbody>{plans.items.map(row=><tr key={row.id}><td>{row.title}</td><td>{row.bankName}</td><td>{row.termMonths.toLocaleString("fa-IR")}</td><td>{row.interestTerms}</td></tr>)}</tbody></table></div>:<p>طرحی ثبت نشده است.</p>}<nav aria-label="صفحه‌بندی طرح‌ها">{page>1&&<Link href={path+"?page="+(page-1)}>صفحه قبل</Link>} <span>صفحه {page.toLocaleString("fa-IR")}</span> {plans.hasMore&&page<10000&&<Link href={path+"?page="+(page+1)}>صفحه بعد</Link>}</nav></>:<p>دسترسی مشاهده طرح‌ها در دسترس نیست.</p>;
 if(kind==="bank")return <BankPortalFrame id={id} bankName={name} section="employee" employee funding={false} allowLogout={process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true"}>
   <header className={shell.header+" "+bankStyles.productHeader}><div className={shell.headerCopy}><h1>خانه</h1><p>میزکار کارکنان بانک</p></div></header>
   <section className={bankStyles.surface}><h2>عضویت فعال بانک</h2><p>حساب شما برای همین بانک معرفی و تأیید شده است.</p>{planList}</section>
 </BankPortalFrame>;
 return <OrganizationPortalFrame id={id} name={name} section="employee" employee>
   <header className={orgStyles.header}><div className={orgStyles.headerCopy}><h1>خانه</h1><p>میزکار کارکنان سازمان</p></div></header>
   <section className={orgStyles.surface}><h2>عضویت فعال سازمان</h2><p>حساب شما برای همین سازمان معرفی و تأیید شده است.</p>{planList}</section>
 </OrganizationPortalFrame>;
}
