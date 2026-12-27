import "server-only";
import { headers } from "next/headers";
import { brokerageAuthorization } from "@/lib/brokerageWebTransport";
import { bankIngressAuthorization } from "@/lib/bankIngressAuthorization";
import { requestPartnerStaffNominations, type PartnerStaffKind, type StaffNominationOperation } from "@/lib/partnerStaffNominations";

export async function delegatedStaffRequest(kind: PartnerStaffKind, partnerId: string, operation: StaffNominationOperation) {
  const incoming = await headers();
  const bankIngress = kind === "bank" && process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED === "true";
  const orgIngress=kind==="organization"&&process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true";
  const lifecycle=operation.type==="preparations"||operation.type==="activate"||operation.type==="bind";
  const planAccess=operation.type==="planAccess"||operation.type==="grantPlan"||operation.type==="revokePlan";
  const issuerRole=operation.type==="issuerRoles"||operation.type==="issueRole";
  return requestPartnerStaffNominations({
    enabled:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED === "true" && (bankIngress||orgIngress||process.env.NODE_ENV === "development")&&
      (!lifecycle||process.env.CHARKHOONE_DELEGATED_STAFF_LIFECYCLE_WEB_ENABLED==="true")&&
      (!issuerRole||process.env.CHARKHOONE_DELEGATED_STAFF_ROLE_WEB_ENABLED==="true")&&
      (!planAccess||process.env.CHARKHOONE_DELEGATED_STAFF_PLAN_ACCESS_WEB_ENABLED==="true"),
    authorization:kind==="organization"?brokerageAuthorization(orgIngress,process.env.NODE_ENV==="development",incoming.get("authorization"),incoming.get("x-forwarded-access-token")):bankIngressAuthorization(kind,bankIngress,incoming.get("authorization"),incoming.get("x-forwarded-access-token")),
    allowPrivateBankApi:bankIngress,
    allowPrivateOrganizationApi:orgIngress,
    apiBaseUrl:process.env.CHARKHOONE_API_BASE_URL ?? "",
    browserOrigin:incoming.get("origin"),
    configuredBrowserOrigin:process.env.CHARKHOONE_DELEGATED_STAFF_WEB_ORIGIN ?? "",
    allowLocalHttp:process.env.NODE_ENV === "development",
  },kind,partnerId,operation);
}
