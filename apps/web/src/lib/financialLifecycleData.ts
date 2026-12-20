export type FinancialLifecycle={
  contractId:string;role:"Tenant"|"Owner";contractStatus:string;
  recordedMonthCount:number;closedMonthCount:number;unclosedMonthCount:number;lastRecordedDueAtUtc:string|null;
  ownPaymentsAwaitingReconciliationCount:number;unresolvedCoverageCount:number;openLostFundReturnCount:number;
  cancellationSettlementStatus:string|null;cancellationCompletedAtUtc:string|null;
};
const guid=/^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i;
const contractStates=new Set(["Draft","AwaitingFunding","AwaitingCompletion","Active","SettlementPending","Settled","CancellationPending","Cancelled"]);
const cancellationStates=new Set(["Pending","Unknown","Failed","Completed"]);
const nonnegative=(v:unknown):v is number=>typeof v==="number"&&Number.isSafeInteger(v)&&v>=0;
const dateOrNull=(v:unknown):v is string|null=>v===null||(typeof v==="string"&&Number.isFinite(Date.parse(v)));
export function parseFinancialLifecycle(value:unknown,contractId:string):FinancialLifecycle|null{
  if(typeof value!=="object"||value===null||Array.isArray(value))return null;
  const v=value as Record<string,unknown>;
  if(typeof v.contractId!=="string"||!guid.test(v.contractId)||v.contractId.toLowerCase()!==contractId.toLowerCase()||
    (v.role!=="Tenant"&&v.role!=="Owner")||!contractStates.has(String(v.contractStatus))||
    !nonnegative(v.recordedMonthCount)||!nonnegative(v.closedMonthCount)||!nonnegative(v.unclosedMonthCount)||
    v.closedMonthCount+v.unclosedMonthCount!==v.recordedMonthCount||
    !nonnegative(v.ownPaymentsAwaitingReconciliationCount)||!nonnegative(v.unresolvedCoverageCount)||
    !nonnegative(v.openLostFundReturnCount)||!dateOrNull(v.lastRecordedDueAtUtc)||
    (v.recordedMonthCount===0)!==(v.lastRecordedDueAtUtc===null)||
    (v.cancellationSettlementStatus!==null&&!cancellationStates.has(String(v.cancellationSettlementStatus)))||
    !dateOrNull(v.cancellationCompletedAtUtc)||
    (v.cancellationSettlementStatus!=="Completed"&&v.cancellationCompletedAtUtc!==null)||
    (v.cancellationSettlementStatus==="Completed"&&v.cancellationCompletedAtUtc===null)||
    (v.cancellationSettlementStatus===null&&v.cancellationCompletedAtUtc!==null))return null;
  return v as FinancialLifecycle;
}
export function cancellationLabel(status:string|null){
  switch(status){
    case null:return "هنوز پرونده تسویه فسخ ثبت نشده است";
    case "Pending":return "تسویه فسخ در انتظار انتقال یا تطبیق";
    case "Unknown":return "نتیجه تسویه فسخ نامشخص است";
    case "Failed":return "تسویه فسخ ناموفق؛ نیازمند بررسی";
    case "Completed":return "تسویه فسخ در سامانه تکمیل شده است";
    default:return "وضعیت تسویه فسخ نامشخص";
  }
}
