import { pilotApiRequest, isAdminPreviewMode } from "@/lib/pilotOperations";

export const partnerKinds = ["banks", "organizations", "brokerages"] as const;
export type PartnerKind = (typeof partnerKinds)[number];
export const partnerLabels: Record<PartnerKind, string> = {
  banks: "بانک‌ها", organizations: "سازمان‌ها", brokerages: "کارگزاری‌ها",
};
export type PartnerEntry = { id: string; name: string; bankId?: string; isActive?: boolean };
export type PartnerPage = { items: PartnerEntry[]; page: number; pageSize: number; hasMore: boolean };
export function isPartnerKind(value: unknown): value is PartnerKind {
  return typeof value === "string" && partnerKinds.some(kind => kind === value);
}
export function partnerRegistrationEnabled() {
  return !isAdminPreviewMode() && process.env.CHARKHOONE_ADMIN_PARTNER_REGISTRATION_ENABLED === "true";
}
export async function listPartners(kind: PartnerKind, page: number): Promise<PartnerPage> {
  if (!isPartnerKind(kind)) throw new Error("Invalid partner kind");
  return pilotApiRequest<PartnerPage>(`/api/v1/admin/${kind}?page=${page}&pageSize=25`);
}
export async function registerPartner(kind: PartnerKind, id: string, name: string, bankId: string) {
  if (!partnerRegistrationEnabled() || !isPartnerKind(kind)) throw new Error("Registration disabled");
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id) ||
      /^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(id)) throw new Error("Invalid registration ID");
  return pilotApiRequest<PartnerEntry>(`/api/v1/admin/${kind}/${id}`, {
    method: "PUT", headers: { "content-type": "application/json" },
    body: JSON.stringify(kind === "banks" ? { name, bankId } : { name }),
  });
}
