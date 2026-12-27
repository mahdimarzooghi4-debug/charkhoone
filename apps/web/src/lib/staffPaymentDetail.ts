// Staff detail projection intentionally excludes raw account, beneficiary,
// external-reference, case and contract identifiers. An unexpected field is
// a rejected payload, never a tolerated expansion of the read permission.
const fields=["paymentInstructionId","kind","amountRial","paymentStatus","contractMonthNumber","externalTransactionStatus","hasRecordedBeneficiary","hasExternalTransaction","hasExternalReference","hasReason","dueAtUtc","updatedAtUtc"];
const canonicalId=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const enumerated=(v:unknown):v is string=>typeof v==="string"&&/^[A-Za-z][A-Za-z0-9]{0,63}$/.test(v);
const date=(v:unknown):v is string=>typeof v==="string"&&v.length<=64&&/^\d{4}-\d{2}-\d{2}T/.test(v)&&Number.isFinite(Date.parse(v));
export type StaffPaymentDetail={paymentInstructionId:string;kind:string;amountRial:string;paymentStatus:string;contractMonthNumber:number;externalTransactionStatus:string|null;
 hasRecordedBeneficiary:boolean;hasExternalTransaction:boolean;hasExternalReference:boolean;hasReason:boolean;dueAtUtc:string;updatedAtUtc:string};
export function parseStaffPaymentDetail(value:unknown,expectedId:string):StaffPaymentDetail|null{
 if(!canonicalId(expectedId)||!value||typeof value!=="object"||Array.isArray(value))return null;
 const v=value as Record<string,unknown>;
 if(Object.keys(v).length!==fields.length||fields.some(k=>!Object.hasOwn(v,k))||v.paymentInstructionId!==expectedId||!enumerated(v.kind)||
    !enumerated(v.paymentStatus)||typeof v.amountRial!=="string"||!/^\d{1,28}(?:\.\d{1,28})?$/.test(v.amountRial)||
    typeof v.contractMonthNumber!=="number"||!Number.isSafeInteger(v.contractMonthNumber)||v.contractMonthNumber<1||v.contractMonthNumber>120||
    (v.externalTransactionStatus!==null&&!enumerated(v.externalTransactionStatus))||!date(v.dueAtUtc)||!date(v.updatedAtUtc)||
    ["hasRecordedBeneficiary","hasExternalTransaction","hasExternalReference","hasReason"].some(k=>typeof v[k]!=="boolean"))return null;
 if(!v.hasExternalTransaction&&(v.externalTransactionStatus!==null||v.hasExternalReference||v.hasReason))return null;
 return v as StaffPaymentDetail;
}
