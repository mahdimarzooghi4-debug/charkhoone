import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

export type SettingsHealth = { environment: string; checkedAtUtc: string; postgres: string; rabbitmq: string };
export type SettingsPlan = { id: string; planId: string; version: string; title: string; scope: string; status: string; termMonths: number };
export type SettingsPlans = { page: number; hasMore: boolean; items: SettingsPlan[] };
export const settingsHealthLabels: Record<string, string> = { Healthy: "سالم", Degraded: "نیازمند بررسی", Unhealthy: "ناسالم", Disabled: "غیرفعال در پیکربندی", Unknown: "نامشخص" };
export function settingsHealthLabel(value: string | undefined) {
  return value && Object.hasOwn(settingsHealthLabels,value) ? settingsHealthLabels[value] : "نامشخص";
}
export async function readSettingsHealth(): Promise<SettingsHealth | null> {
  if (isAdminPreviewMode()) return null;
  try { return await pilotApiRequest<SettingsHealth>("/api/v1/pilot/settings/health", { signal: AbortSignal.timeout(10000) }); }
  catch { return null; }
}
export async function readSettingsPlans(page: number): Promise<SettingsPlans | null> {
  if (isAdminPreviewMode()) return null;
  try { return await pilotApiRequest<SettingsPlans>(`/api/v1/pilot/settings/financial-products?page=${page}`, { signal: AbortSignal.timeout(10000) }); }
  catch { return null; }
}
export async function testSettingsCalculator(cash: string, rent: string): Promise<{ fullDepositRial: string; conversionRatio: string } | null> {
  if (isAdminPreviewMode() || !/^[0-9]{1,16}$/.test(cash) || !/^[0-9]{1,16}$/.test(rent)) return null;
  try {
    return await pilotApiRequest(`/api/v1/pilot/settings/calculator?cashDepositRial=${cash}&monthlyRentRial=${rent}`, {signal: AbortSignal.timeout(10000)});
  } catch { return null; }
}

export type CatalogLender={id:string;partnerCode:number;name:string};
export type CatalogDraft={id:string;title:string;interestTerms:string;termMonths:number;version:string};
export type MembershipPlan={id:string;revision:number;name:string;uses:number;capRial:string;feeRial:string;status:"Draft"|"Published"|"Suspended"};
export type MembershipPage={page:number;hasMore:boolean;items:MembershipPlan[]};
async function readCatalog<T>(path:string):Promise<T|null>{
  if(isAdminPreviewMode())return null;
  try{return await pilotApiRequest<T>(`/api/v1/pilot/settings/${path}`,{signal:AbortSignal.timeout(10000)});}catch{return null;}
}
export const readCatalogStatus=()=>readCatalog<{enabled:boolean}>("catalog-status");
export const readCatalogLenders=()=>readCatalog<CatalogLender[]>("financial-products/lenders");
export const readMembershipPlans=(page:number)=>readCatalog<MembershipPage>(`membership-plans?page=${page}`);
export const readFinancialDraft=(id:string)=>/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(id)?readCatalog<CatalogDraft>(`financial-products/draft/${id}`):Promise.resolve(null);

export type GeneralSettings={name:string;supportEmail:string;supportPhone:string;acceptNewCases:boolean;acceptNewRegistration:boolean;maintenance:boolean;maintenanceMessage:string};
export type WebsiteSettings={heroTitle:string;heroBody:string;audienceTitle:string;processTitle:string;benefitsTitle:string;ctaTitle:string;address:string};
export type SettingsSnapshot<T>={revision:number;value:T};
export type WebsiteSnapshots={draft:SettingsSnapshot<WebsiteSettings>;live:SettingsSnapshot<WebsiteSettings>};
export type SmsConfiguration={configured:boolean;registrationEnabled:boolean;templateId:number|null};
export const readGeneralSettings=()=>readCatalog<SettingsSnapshot<GeneralSettings>>("general");
export const readWebsiteSettings=()=>readCatalog<WebsiteSnapshots>("website");
export const readSmsConfiguration=()=>readCatalog<SmsConfiguration>("sms");

export type CalculatorPolicy={minDepositRial:number;maxDepositRial:number;minRentRial:number;maxRentRial:number;conversionRatio:number};
export const readCalculatorPolicy=()=>readCatalog<SettingsSnapshot<CalculatorPolicy>>("calculator-policy");
