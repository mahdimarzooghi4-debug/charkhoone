import {notFound} from "next/navigation";
import {isStaffNominationId,isPartnerStaffKind} from "@/lib/partnerStaffNominations";
import {BankPortalFrame} from "../../BankPortalFrame";
import {OrganizationPortalFrame} from "../../OrganizationPanel";
import {scopedEmployeeRequest} from "../../scopedEmployeeApi";
import shell from "@/app/bank/panel.module.css";
import bankStyles from "../[section]/bank-read.module.css";
import orgStyles from "../../organization-product.module.css";

export const dynamic="force-dynamic";
export default async function ScopedPartnerEmployeePage({params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;if(!isPartnerStaffKind(kind)||!isStaffNominationId(id))notFound();
 const result=await scopedEmployeeRequest(kind,{type:"overview",partnerId:id});if(result?.type!=="overview")notFound();
 const name=result.data.name;
 if(kind==="bank")return <BankPortalFrame id={id} bankName={name} section="employee" employee funding={false} allowLogout={process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED==="true"}>
   <header className={shell.header+" "+bankStyles.productHeader}><div className={shell.headerCopy}><h1>خانه</h1><p>میزکار کارکنان بانک</p></div></header>
   <section className={bankStyles.surface}><h2>عضویت فعال بانک</h2><p>حساب شما برای همین بانک معرفی و تأیید شده است.</p><p>اختیار مستقل مشاهده طرح‌ها، بررسی پرونده‌ها یا عملیات مالی هنوز به این حساب اعطا نشده است.</p></section>
 </BankPortalFrame>;
 return <OrganizationPortalFrame id={id} name={name} section="employee" employee>
   <header className={orgStyles.header}><div className={orgStyles.headerCopy}><h1>خانه</h1><p>میزکار کارکنان سازمان</p></div></header>
   <section className={orgStyles.surface}><h2>عضویت فعال سازمان</h2><p>حساب شما برای همین سازمان معرفی و تأیید شده است.</p><p>اختیار مستقل مشاهده طرح‌ها، پرسنل یا امور مالی هنوز به این حساب اعطا نشده است.</p></section>
 </OrganizationPortalFrame>;
}
