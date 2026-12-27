import { PartnerAccessPending } from "../PartnerAccessPending";
import { OrganizationSelector } from "./OrganizationPanel";
import Link from "next/link";
import { notFound, redirect } from "next/navigation";
import { requestAccessibleBanks } from "@/lib/bankReadSummary";
import { bankReadContext } from "./bankReadContext";
import shell from "@/app/bank/panel.module.css";
import {scopedEmployeeRequest} from "./scopedEmployeeApi";

export const dynamic="force-dynamic";
export default async function BankSelector({params}:{params:Promise<{kind:string}>}){
  const {kind}=await params;
  if(kind==="organization") {
    if(process.env.NODE_ENV!=="development"&&(process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED!=="true"||(process.env.CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED!=="true"&&process.env.CHARKHOONE_ORGANIZATION_EMPLOYEE_WEB_ENABLED!=="true")))return <PartnerAccessPending kind="organization"/>;
    return <OrganizationSelector/>;
  }
  if(kind!=="bank")notFound();
  if(process.env.NODE_ENV!=="development"&&(process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED!=="true"||(process.env.CHARKHOONE_BANK_READ_WEB_ENABLED!=="true"&&process.env.CHARKHOONE_BANK_EMPLOYEE_WEB_ENABLED!=="true")))return <PartnerAccessPending kind="bank"/>;
  const context=await bankReadContext();
  const banks=await requestAccessibleBanks(context);
  if(!banks){const employee=await scopedEmployeeRequest("bank",{type:"list",page:1});if(employee?.type!=="list")notFound();
    if(!employee.data.hasMore&&employee.data.items.length===1)redirect("/partner/bank/"+employee.data.items[0].partnerId+"/employee");
    return <main dir="rtl" className={shell.page}><section className={shell.mainContent}><header className={shell.header}><div>{context.allowInternalApiHttp&&<a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank">خروج از حساب</a>}<img src="/brand/dashboard-logo.png" alt="چارخونه" width={150} height={62}/></div><div className={shell.headerCopy}><h1>بانک من</h1><p>عضویت کارکنان</p></div></header>{employee.data.items.length===0?<article className={shell.kpi}>عضویت فعالی برای شما ثبت نشده است.</article>:employee.data.items.map(row=><Link key={row.partnerId} className={shell.quickCard} href={"/partner/bank/"+row.partnerId+"/employee"}><span>{row.name} · ورود به پنل</span>‹</Link>)}</section></main>;
  }
  if(banks.length===1)redirect("/partner/bank/"+encodeURIComponent(banks[0].partnerId)+"/summary");
  return <main dir="rtl" className={shell.page}><section className={shell.mainContent}>
    <header className={shell.header}><div>{context.allowInternalApiHttp&&<a href="/bank-auth/sign_out?rd=%2Fpartner%2Fbank">خروج از حساب</a>}<img src="/brand/dashboard-logo.png" alt="چارخونه" width={150} height={62}/></div><div className={shell.headerCopy}><h1>پنل بانک</h1><p>بانک دارای دسترسی مجاز برای حساب شما</p></div></header>
    {banks.length===0?<article className={shell.kpi}><p>در حال حاضر دسترسی فعال مشاهده اطلاعات بانک برای این حساب ثبت نشده است. مدیریت مرکزی می‌تواند دسترسی را بررسی کند.</p></article>:
      banks.map(bank=><Link key={bank.partnerId} className={shell.quickCard} href={"/partner/bank/"+bank.partnerId+"/summary"}><span>{bank.bankName} · ورود به پنل</span>‹</Link>)}
  </section></main>;
}
