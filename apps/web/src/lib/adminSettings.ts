import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

export type SettingsHealth = { environment: string; checkedAtUtc: string; postgres: string; rabbitmq: string };
export type SettingsPlan = { planId: string; version: string; title: string; scope: string; status: string; termMonths: number };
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
