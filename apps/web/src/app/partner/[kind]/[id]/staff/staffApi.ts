import "server-only";
import { headers } from "next/headers";
import { requestPartnerStaffNominations, type PartnerStaffKind, type StaffNominationOperation } from "@/lib/partnerStaffNominations";

export async function delegatedStaffRequest(kind: PartnerStaffKind, partnerId: string, operation: StaffNominationOperation) {
  const incoming = await headers();
  return requestPartnerStaffNominations({
    enabled:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED === "true",
    authorization:incoming.get("authorization"),
    apiBaseUrl:process.env.CHARKHOONE_API_BASE_URL ?? "",
    browserOrigin:incoming.get("origin"),
    configuredBrowserOrigin:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ORIGIN ?? "",
    allowLocalHttp:process.env.NODE_ENV === "development",
  },kind,partnerId,operation);
}
