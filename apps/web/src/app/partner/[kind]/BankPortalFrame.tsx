import Link from "next/link";
import shell from "@/app/bank/panel.module.css";
import styles from "./[id]/[section]/bank-read.module.css";
import { bankIdentityName } from "@/lib/bankDisplay";
export const bankSections=[
  ["summary","خانه","home"],["requests","درخواست‌ها","requests"],["plans","طرح‌ها","plans"],["receive-pay","دریافت و پرداخت","payments"],["settings","تنظیمات","settings"],
] as const;
export function BankPortalFrame({id,bankName,managerName,section,allowLogout,funding,employee=false,children}:{id:string;bankName:string;managerName?:string|null;section:string;allowLogout?:boolean;funding:boolean;employee?:boolean;children:React.ReactNode}){
 const prefix="/partner/bank/"+id;
 return <main className={shell.page+" "+styles.productPanel} dir="rtl">
  <section className={shell.mainContent+" "+styles.productMain}>{children}</section>
  <aside className={shell.sidebar+" "+styles.productSidebar}><div className={shell.brand+" "+styles.productBrand}><img className={shell.logo} src="/brand/dashboard-logo.png" alt="چارخونه" width={127} height={55}/>
   <div className={shell.bankIdentity+" "+styles.productIdentity}><strong>{bankIdentityName(bankName)}</strong>{managerName&&<span className={styles.managerName}>{managerName}</span>}<span>{employee?"کارمند بانک":"مدیر بانک"}</span></div></div>
   <nav className={shell.nav} aria-label="منوی بانک">{(employee?[["employee","خانه","home"]] as const:bankSections).map(([key,label,icon])=><Link key={key} href={prefix+"/"+key} data-bank-nav={key} aria-current={section===key?"page":undefined} className={shell.navItem+(section===key?" "+shell.navActive:"")}><span>{label}</span><img src={"/brand/bank-preview-"+icon+".svg"} alt=""/></Link>)}
    {!employee&&funding&&<Link href={prefix+"/funding-evidence"} data-bank-nav="funding-evidence" aria-current={section==="funding-evidence"?"page":undefined} className={shell.navItem+(section==="funding-evidence"?" "+shell.navActive:"")}><span>ثبت رسید پرداخت</span><img src="/brand/bank-preview-payments.svg" alt=""/></Link>}
    {allowLogout&&<a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank" className={shell.navItem+" "+shell.logout}><span>خروج از حساب</span></a>}
   </nav>
  </aside>
 </main>;
}
