export const grades = ["A1","A2","A3","B1","B2","B3","C1","C2","C3","D1","D2","D3","E1","E2","E3"] as const;
export type Grade=typeof grades[number];
export type EstimateInputs={cashDepositRial:string;monthlyRentRial:string;creditSubGrade:Grade;annualInterestPercent:string};
const amountKeys=["rentEquivalentRial","fullDepositRial","estimatedLoanRial","minimumGradeLoanRial","maximumGradeLoanRial","tenantContributionRial","monthlyInterestRial","twelveMonthInterestRial","ownerGrossRial","ownerFeeRial","ownerNetRial"] as const;
export type FinancingEstimate=EstimateInputs & Record<typeof amountKeys[number],string> & {estimateOnly:true;conversionRatio:string;gradeRatio:string;ownerFeeRate:string;termMonths:12;monthlyDifferenceRial:string};
const record=(x:unknown):x is Record<string,unknown>=>!!x&&typeof x==="object"&&!Array.isArray(x);
const uint=(x:unknown):x is string=>typeof x==="string"&&/^\d{1,28}$/.test(x);
const decimal=(x:unknown):x is string=>typeof x==="string"&&/^\d{1,3}(\.\d{1,28})?$/.test(x);
const canonicalDecimal=(s:string)=>{const [w,f=""]=s.split(".");return BigInt(w).toString()+"."+f.replace(/0+$/,"");};
export function parseFinancingEstimate(v:unknown,expected:EstimateInputs):FinancingEstimate|null {
 if(!record(v)||v.estimateOnly!==true||v.termMonths!==12||v.creditSubGrade!==expected.creditSubGrade||v.cashDepositRial!==expected.cashDepositRial||v.monthlyRentRial!==expected.monthlyRentRial||
  !decimal(v.annualInterestPercent)||canonicalDecimal(v.annualInterestPercent)!==canonicalDecimal(expected.annualInterestPercent)||!decimal(v.conversionRatio)||Number(v.conversionRatio)<=0||Number(v.conversionRatio)>1||
  !decimal(v.gradeRatio)||Number(v.gradeRatio)<.3||Number(v.gradeRatio)>.55||!decimal(v.ownerFeeRate)||Number(v.ownerFeeRate)!==.005||
  !amountKeys.every(k=>uint(v[k]))||typeof v.monthlyDifferenceRial!=="string"||!/^[-]?\d{1,28}$/.test(v.monthlyDifferenceRial))return null;
 const x=v as FinancingEstimate; const n=(k:typeof amountKeys[number])=>BigInt(x[k]);
 if(n("fullDepositRial")!==BigInt(expected.cashDepositRial)+n("rentEquivalentRial")||n("fullDepositRial")!==n("estimatedLoanRial")+n("tenantContributionRial")||n("minimumGradeLoanRial")>n("estimatedLoanRial")||n("estimatedLoanRial")>n("maximumGradeLoanRial")||n("ownerGrossRial")!==n("ownerNetRial")+n("ownerFeeRial")||n("twelveMonthInterestRial")!==12n*n("monthlyInterestRial")||BigInt(x.monthlyDifferenceRial)!==BigInt(expected.monthlyRentRial)-n("monthlyInterestRial"))return null;
 return x;
}
export function normalizePersian(s:string){return s.replace(/[۰-۹]/g,d=>String("۰۱۲۳۴۵۶۷۸۹".indexOf(d))).replace(/[٠-٩]/g,d=>String("٠١٢٣٤٥٦٧٨٩".indexOf(d))).replace(/[٬,\s]/g,"").replace(/٫/g,".");}
export function rialFromToman(s:string){const x=normalizePersian(s);return /^\d{1,15}$/.test(x)?(BigInt(x)*10n).toString():null;}
// Deterministic grouping avoids missing BigInt locale support on Android.
const persianDigits = (s:string) => s.replace(/[0-9]/g, d => "۰۱۲۳۴۵۶۷۸۹"[Number(d)]);
const groupInteger = (s:string) => persianDigits(s.replace(/\B(?=(\d{3})+(?!\d))/g,"٬"));
export function formatTomanInput(s:string) {
 const x=normalizePersian(s);
 return /^\d{1,15}$/.test(x)?groupInteger(x):x===""?"":persianDigits(s);
}
export function formatToman(s:string){if(!/^-?\d{1,28}$/.test(s))return "—";const value=BigInt(s);const v=value<0n?-value:value;return (value<0n?"−":"")+groupInteger((v/10n).toString())+(v%10n?"٫"+persianDigits((v%10n).toString()):"")+" تومان";}
