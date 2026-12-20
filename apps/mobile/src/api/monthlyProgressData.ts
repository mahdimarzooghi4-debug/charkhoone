export type MonthlyPayment={paymentInstructionId:string;status:string;amountRial:string;requiresReconciliation:boolean};
export type MonthlyProgressItem={month:number;dueAtUtc:string;obligationStatus:string;closedAtUtc:string|null;payments:MonthlyPayment[]};
export type MonthlyProgress={contractId:string;role:"Tenant"|"Owner";contractStatus:string;months:MonthlyProgressItem[]};
const id=/^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i;
const statuses=new Set(["Draft","AwaitingFunding","AwaitingCompletion","Active","SettlementPending","Settled","CancellationPending","Cancelled"]);
const money=/^\\d{1,40}(?:\\.\\d{1,28})?$/;
const paymentStates=new Set(["Pending","Created","Failed","Unknown","ReconciliationRequired","ArrearsBlocked","Succeeded","Reversed","Open","Cancelled"]);
const isRecord=(v:unknown):v is Record<string,unknown>=>typeof v==="object"&&v!==null&&!Array.isArray(v);
const isDate=(v:unknown):v is string=>typeof v==="string"&&Number.isFinite(Date.parse(v));
function payment(v:unknown):v is MonthlyPayment{
 if(!isRecord(v)||typeof v.paymentInstructionId!=="string"||!id.test(v.paymentInstructionId)||
    typeof v.status!=="string"||!paymentStates.has(v.status)||
    typeof v.amountRial!=="string"||!money.test(v.amountRial)||
    typeof v.requiresReconciliation!=="boolean")return false;
 if(["Unknown","ReconciliationRequired"].includes(v.status)&&!v.requiresReconciliation)return false;
 return true;
}
export function parseMonthlyProgress(v:unknown,expectedId:string):MonthlyProgress|null{
 if(!isRecord(v)||typeof v.contractId!=="string"||!id.test(v.contractId)||
    v.contractId.toLowerCase()!==expectedId.toLowerCase()||
    (v.role!=="Tenant"&&v.role!=="Owner")||!statuses.has(String(v.contractStatus))||
    !Array.isArray(v.months))return null;
 let previous=0;
 for(const entry of v.months){
   if(!isRecord(entry)||typeof entry.month!=="number"||!Number.isSafeInteger(entry.month)||
      entry.month<1||entry.month<=previous||!isDate(entry.dueAtUtc)||
      typeof entry.obligationStatus!=="string"||entry.obligationStatus.length<1||entry.obligationStatus.length>80||
      !(entry.closedAtUtc===null||isDate(entry.closedAtUtc))||
      !Array.isArray(entry.payments)||!entry.payments.every(payment))return null;
   const ids=new Set(entry.payments.map((p:MonthlyPayment)=>p.paymentInstructionId.toLowerCase()));
   if(ids.size!==entry.payments.length)return null;
   previous=entry.month;
 }
 return v as MonthlyProgress;
}
export function obligationLabel(status:string){
 switch(status){
  case "Open":return "باز";
  case "Missed":return "سررسید گذشته / معوق";
  case "Covered":return "پوشش‌داده‌شده از منابع";
  case "Closed":return "بسته‌شده";
  case "Paid":return "پرداخت‌شده";
  default:return "وضعیت ثبت‌شده: "+status;
 }
}
