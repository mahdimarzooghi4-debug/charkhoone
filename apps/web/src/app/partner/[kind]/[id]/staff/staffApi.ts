import "server-only";
import { headers } from "next/headers";
import { bankIngressAuthorization } from "@/lib/bankIngressAuthorization";
import { requestPartnerStaffNominations, type PartnerStaffKind, type StaffNominationOperation } from "@/lib/partnerStaffNominations";

export async function delegatedStaffRequest(kind: PartnerStaffKind, partnerId: string, operation: StaffNominationOperation) {
  const incoming = await headers();
  const bankIngress = kind === "bank" && process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED === "true";
  return requestPartnerStaffNominations({
    enabled:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED === "true" && (kind !== "bank" || bankIngress || process.env.NODE_ENV === "development"),
    authorization:bankIngressAuthorization(kind,bankIngress,incoming.get("authorization"),incoming.get("x-forwarded-access-token")),
    allowPrivateBankApi:bankIngress,
    apiBaseUrl:process.env.CHARKHOONE_API_BASE_URL ?? "",
    browserOrigin:incoming.get("origin"),
    configuredBrowserOrigin:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ORIGIN ?? "",
    allowLocalHttp:process.env.NODE_ENV === "development",
  },kind,partnerId,operation);
}
