export type CustomerSettlement = {
  contractId:string; role:"Tenant"|"Owner"; contractStatus:string;
  bankReturnStatus:string; bankPrincipalRial:string|null;
  tenantResidualStatus:string|null; tenantResidualRial:string|null; completedAtUtc:string|null;
};
const guid=/^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i;
const statuses=new Set(["NotStarted","Pending","Unknown","Failed","Succeeded","Confirmed","NotRequired"]);
const contractStates=new Set(["Draft","AwaitingFunding","AwaitingCompletion","Active","SettlementPending","Settled","CancellationPending","Cancelled"]);
const money=(v:unknown):v is string=>typeof v==="string"&&/^\\d{1,40}(?:\\.\\d{1,28})?$/.test(v);
export function parseCustomerSettlement(value:unknown,contractId:string):CustomerSettlement|null {
  if(typeof value!=="object"||value===null||Array.isArray(value))return null;
  const v=value as Record<string,unknown>;
  if(typeof v.contractId!=="string"||!guid.test(v.contractId)||v.contractId.toLowerCase()!==contractId.toLowerCase()||
     (v.role!=="Tenant"&&v.role!=="Owner")||!contractStates.has(String(v.contractStatus))||
     !statuses.has(String(v.bankReturnStatus))||
     (v.completedAtUtc!==null&&(typeof v.completedAtUtc!=="string"||!Number.isFinite(Date.parse(v.completedAtUtc)))))return null;
  if(v.role==="Owner"){
    if(v.bankPrincipalRial!==null||v.tenantResidualStatus!==null||v.tenantResidualRial!==null)return null;
  }else if(v.bankReturnStatus==="NotStarted"){
    if(v.bankPrincipalRial!==null||v.tenantResidualStatus!==null||v.tenantResidualRial!==null)return null;
  }else if(!money(v.bankPrincipalRial)||!statuses.has(String(v.tenantResidualStatus))||!money(v.tenantResidualRial))return null;
  if(v.bankReturnStatus==="NotStarted"&&v.completedAtUtc!==null)return null;
  if(v.completedAtUtc!==null&&v.contractStatus!=="Settled")return null;
  return v as CustomerSettlement;
}
export function settlementTransferLabel(status:string) {
  switch(status){
    case "NotStarted":return "تسویه هنوز آغاز نشده است";
    case "Pending":return "در انتظار انتقال و تطبیق مالی";
    case "Unknown":return "نتیجه انتقال نامشخص؛ نیازمند تطبیق";
    case "Failed":return "انتقال ناموفق";
    case "Succeeded":case "Confirmed":return "تأییدشده با مستندات مالی";
    case "NotRequired":return "انتقال لازم نیست";
    default:return "وضعیت نامشخص";
  }
}
