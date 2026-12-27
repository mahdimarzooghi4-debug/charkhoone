import type { ProvisioningResult } from "@/lib/adminAccountProvisioning";

// Derive a target only from the actor-scoped provisioning GET, not a URL
// subject or user ID. Missing, stale, disabled or wrong-scope evidence denies.
export function scopedAppointmentTarget(record: ProvisioningResult, kind: string, partner: string): string | undefined {
  const valid = (value: unknown): value is string => typeof value === "string" &&
    /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value) &&
    value !== "00000000-0000-0000-0000-000000000000";
  if (record.state !== "created" || record.activationState !== "activated" || record.accountState !== "enabled" ||
      !valid(record.subject) || !valid(record.internalUserId)) return undefined;
  switch (record.category) {
    case "internal-staff":
      return kind === "internal" && partner === "" && record.partnerId === null ? record.internalUserId : undefined;
    case "bank-manager": case "bank-staff":
      return kind === "banks" && valid(partner) && record.partnerId === partner ? record.internalUserId : undefined;
    case "organization-manager": case "organization-staff":
      return kind === "organizations" && valid(partner) && record.partnerId === partner ? record.internalUserId : undefined;
    case "brokerage-manager":
      return kind === "brokerages" && valid(partner) && record.partnerId === partner ? record.internalUserId : undefined;
    default: return undefined;
  }
}
