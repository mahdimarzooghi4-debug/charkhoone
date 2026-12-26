import type { ContractDraft } from "../app/user/contracts/register/khodnevis-fields";
export type ConfirmedIntake={applicationId:string;status:string;revision:string;summary:ContractDraft;bankConsentRecorded:boolean};
const obj=(x:unknown):x is Record<string,unknown>=>!!x&&typeof x==="object"&&!Array.isArray(x);
export const intakeId=(x:unknown):x is string=>typeof x==="string"&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(x);
const fields=["trackingCode","owner","tenant","start","end","depositRial","rentRial","address","postalCode","plate","unit"] as const;
export function completeSummary(draft:ContractDraft|null):draft is ContractDraft{
 if(!draft||!draft.trackingCode||draft.trackingCode.page!==1||!/^\d{13}$/.test(draft.trackingCode.value))return false;
 for(const f of ["owner","tenant","start","end","depositRial","rentRial"] as const){if(!draft[f]?.value.trim())return false;}
 return fields.every(f=>{const x=draft[f];return !x||(x.page===1||x.page===2)&&x.value.trim().length>0&&x.value.length<=280&&(!(f==="depositRial"||f==="rentRial")||/^\d+$/.test(x.value));});
}
export function parseIntake(value:unknown):ConfirmedIntake|null{
 if(!obj(value)||!("intake" in value))throw Error("intake_invalid");
 if(value.intake===null)return null;
 const x=value.intake;if(!obj(x)||!intakeId(x.applicationId)||!intakeId(x.revision)||typeof x.status!=="string"||typeof x.bankConsentRecorded!=="boolean"||!obj(x.summary))throw Error("intake_invalid");
 const summary:ContractDraft={};for(const f of fields){const field=x.summary[f];if(field===undefined)continue;if(!obj(field)||typeof field.value!=="string"||(field.page!==1&&field.page!==2))throw Error("intake_invalid");summary[f]={value:field.value,page:field.page};}
 if(!completeSummary(summary))throw Error("intake_invalid");
 return {applicationId:x.applicationId,revision:x.revision,status:x.status,summary,bankConsentRecorded:x.bankConsentRecorded};
}
export function sameSummary(left:ContractDraft,right:ContractDraft):boolean{
 return fields.every(f=>left[f]?.value===right[f]?.value&&left[f]?.page===right[f]?.page);
}
export type IntakeBankSummary={applicationId:string;revision:string;grade:string;planTitle:string;interestTerms:string;termMonths:number;maximumEligibleLoanRial:string;fullDepositRial:string;estimatedContributionRial:string;canSend:boolean;consentRecorded:boolean};
const money=(x:unknown):x is string=>typeof x==="string"&&/^\d{1,30}$/.test(x);
export function parseIntakeBankSummary(x:unknown,id:string):IntakeBankSummary{
 if(!obj(x)||x.applicationId!==id||typeof x.revision!=="string"||!/^\w{64}$/.test(x.revision)||typeof x.grade!=="string"||!(/^[A-E][1-3]$/.test(x.grade))||typeof x.planTitle!=="string"||typeof x.interestTerms!=="string"||x.termMonths!==12||!money(x.maximumEligibleLoanRial)||!money(x.fullDepositRial)||!money(x.estimatedContributionRial)||typeof x.canSend!=="boolean"||typeof x.consentRecorded!=="boolean"||BigInt(x.maximumEligibleLoanRial)<=0n||BigInt(x.maximumEligibleLoanRial)+BigInt(x.estimatedContributionRial)!==BigInt(x.fullDepositRial))throw Error("bank_summary_invalid");
 return x as unknown as IntakeBankSummary;
}
