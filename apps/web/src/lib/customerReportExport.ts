import {faCount,faDate,toman,type CustomerContract,type FinancialActivityItem} from "./customerPanelData";
import type {CustomerReport} from "./customerReportXlsx";
const role=(value:"Owner"|"Tenant")=>value==="Owner"?"مالک":"مستأجر";
const money=(value:string|null)=>value===null?"نامشخص":toman(value);
const exact=(value:string|null)=>value??"نامشخص";
export function contractReport(visible:CustomerContract[],scope:string,label:(status:string)=>string):CustomerReport {
 return {kind:"contracts",title:"گزارش قراردادهای چارخونه",scope,headers:["شناسه قرارداد","نقش","وضعیت","اجاره ماهانه (ریال)","اجاره ماهانه (تومان)","ودیعه نقدی (ریال)","معادل رهن کامل (ریال)","مدت قرارداد (ماه)","تاریخ شروع","آخرین تغییر"],rows:visible.map(c=>[c.contractId,role(c.role),label(c.status),exact(c.monthlyRentRial),money(c.monthlyRentRial),exact(c.terms?.cashDepositRial??null),exact(c.terms?.fullDepositEquivalentRial??null),c.terms?faCount(c.terms.termMonths):"نامشخص",c.terms?`${faCount(c.terms.persianStartYear)}/${faCount(c.terms.persianStartMonth)}/${faCount(c.terms.persianStartDay)}`:"نامشخص",faDate(c.updatedAtUtc)])};
}
export function financialReport(items:FinancialActivityItem[],scope:string,label:(status:string)=>string):CustomerReport {
 return {kind:"finance",title:"گزارش دریافت و پرداخت چارخونه",scope,headers:["شناسه دستور مالی","شناسه قرارداد","نقش","نوع","مبلغ (ریال)","مبلغ (تومان)","وضعیت","ماه قرارداد","سررسید","آخرین تغییر"],rows:items.map(p=>[p.paymentInstructionId,p.contractId,role(p.role),p.role==="Tenant"?"پرداخت سود بانک":"دریافت مالک",p.amountRial,money(p.amountRial),p.requiresReconciliation?"نیازمند تطبیق مالی":label(p.status),faCount(p.contractMonthNumber),faDate(p.dueAtUtc),faDate(p.updatedAtUtc)])};
}
