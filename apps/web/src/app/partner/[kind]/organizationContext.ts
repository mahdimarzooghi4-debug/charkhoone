import "server-only";
import { headers } from "next/headers";
import { brokerageAuthorization } from "@/lib/brokerageWebTransport";
export async function organizationContext(){
 const h=await headers(),ingress=process.env.CHARKHOONE_ORGANIZATION_WEB_INGRESS_ENABLED==="true",dev=process.env.NODE_ENV==="development";
 return {enabled:process.env.CHARKHOONE_ORGANIZATION_PANEL_WEB_ENABLED==="true",authorization:brokerageAuthorization(ingress,dev,h.get("authorization"),h.get("x-forwarded-access-token")),base:process.env.CHARKHOONE_API_BASE_URL??"",allowLocalHttp:dev,allowPrivateApi:ingress};
}
