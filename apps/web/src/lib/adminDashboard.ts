import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

export type DashboardActivity = {
  id: string; aggregateType: string; aggregateId: string; action: string; occurredAtUtc: string;
};

export type AdminDashboard = {
  openCases: number; todayTransactions: number; openReconciliation: number;
  pendingPartnerReturns: number; pendingPartnerRial: string;
  manualToday: number | null; completedToday: number; expiringContracts: number | null;
  registeredCustomers: number | null; unconfirmedOtpSends: number | null;
  activities: DashboardActivity[];
};

export async function readAdminDashboard(): Promise<AdminDashboard | null> {
  if (isAdminPreviewMode()) return null;
  try {
    return await pilotApiRequest<AdminDashboard>("/api/v1/pilot/dashboard", {
      signal: AbortSignal.timeout(12000),
    });
  } catch {
    // No fixture or numeric fallback on authorization, timeout or provider failure.
    return null;
  }
}
