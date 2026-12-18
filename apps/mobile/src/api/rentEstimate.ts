type Request = <T>(path:string,init?:RequestInit)=>Promise<T>;
export type RentPolicy = {minDepositRial:number;maxDepositRial:number;minRentRial:number;maxRentRial:number;conversionRatio:number};
export type RentQuote = {fullDepositRial:string;conversionRatio:string};
const LIMIT=1_000_000_000_000_000;
const isAmount=(n:unknown):n is number=>typeof n==="number"&&Number.isSafeInteger(n)&&n>=0&&n<=LIMIT;
const isRatio=(n:unknown):n is number=>typeof n==="number"&&Number.isFinite(n)&&n>=0.000001&&n<=1;
const record=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);

export function parsePolicy(data:unknown):RentPolicy {
  if(!record(data)||typeof data.revision!=="number"||!Number.isSafeInteger(data.revision)||data.revision<1||!record(data.value))throw Error("calculator_policy_invalid");
  const {minDepositRial,maxDepositRial,minRentRial,maxRentRial,conversionRatio}=data.value;
  if(!isAmount(minDepositRial)||!isAmount(maxDepositRial)||!isAmount(minRentRial)||!isAmount(maxRentRial)||
     minDepositRial>maxDepositRial||minRentRial>maxRentRial||!isRatio(conversionRatio))throw Error("calculator_policy_invalid");
  return {minDepositRial,maxDepositRial,minRentRial,maxRentRial,conversionRatio};
}
export function normalizeRial(value:string):string|null {
  const clean=value.replace(/[۰-۹]/g,d=>String("۰۱۲۳۴۵۶۷۸۹".indexOf(d))).replace(/[٠-٩]/g,d=>String("٠١٢٣٤٥٦٧٨٩".indexOf(d))).replace(/[٬,\s]/g,"");
  if(!/^\d{1,16}$/.test(clean)||!isAmount(Number(clean)))return null;
  return String(Number(clean));
}
export function allowed(policy:RentPolicy,cash:string,rent:string):boolean {
  const c=normalizeRial(cash),r=normalizeRial(rent);
  return c!==null&&r!==null&&Number(c)>=policy.minDepositRial&&Number(c)<=policy.maxDepositRial&&Number(r)>=policy.minRentRial&&Number(r)<=policy.maxRentRial;
}
export function parseQuote(data:unknown):RentQuote {
  if(!record(data)||typeof data.fullDepositRial!=="string"||!/^\d{1,22}$/.test(data.fullDepositRial)||
     typeof data.conversionRatio!=="string"||!/^\d+(?:\.\d+)?$/.test(data.conversionRatio)||!isRatio(Number(data.conversionRatio)))throw Error("calculator_quote_invalid");
  return {fullDepositRial:data.fullDepositRial,conversionRatio:data.conversionRatio};
}
export async function getRentPolicy(request:Request,signal?:AbortSignal):Promise<RentPolicy>{
  return parsePolicy(await request<unknown>("/api/v1/public/calculator-policy",{cache:"no-store",signal}));
}
export async function getRentQuote(request:Request,cash:string,rent:string,signal?:AbortSignal):Promise<RentQuote>{
  const c=normalizeRial(cash),r=normalizeRial(rent);
  if(c===null||r===null)throw Error("calculator_input_invalid");
  return parseQuote(await request<unknown>(`/api/v1/public/calculator?cashDepositRial=${c}&monthlyRentRial=${r}`,{cache:"no-store",signal}));
}
export function formatEstimateRial(value:string|number):string{
  const digits=String(value);
  if(!/^\d+$/.test(digits))return "نامشخص";
  return digits.replace(/\B(?=(\d{3})+(?!\d))/g,"٬").replace(/\d/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)])+" ریال";
}
