import "server-only";
import { headers } from "next/headers";
import { brokerageAuthorization,brokerageApiOrigin } from "@/lib/brokerageWebTransport";
import { requestBrokerageStaffPreparation,type BrokerageStaffPreparationOperation } from "@/lib/brokerageStaffProvisioning";
import {requestEmployeeAgreementGrant,type EmployeeAgreementOperation,requestEmployeeIssuerRole,type EmployeeIssuerRoleOperation} from "@/lib/brokerageEmployeePermissions";

import {requestEmployeeProfitGrant,type EmployeeProfitOperation} from "@/lib/brokerageEmployeeProfitPermissions";

export const isId = (value: string) => /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(value);
export type ScopedStaff = { userId: string; name: string | null; role: "manager" | "viewer" | "operations" | null; isActive: boolean };
type StaffUpdate = { userId: string; active: boolean; role?: "viewer" | "operations" };

export async function staffRequest(id: string, write?: StaffUpdate): Promise<ScopedStaff[] | null> {
  if (process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED !== "true" || !isId(id) ||
      (write && !isId(write.userId))) return null;
  const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
  const authorization=brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
  const origin=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development);
  if(!authorization||!origin)return null;

  const href = new URL(`/api/v1/brokerages/${id}/staff${write ? "/" + write.userId : ""}`, origin);
  try {
    const response = await fetch(href, {
      method: write ? "PUT" : "GET",
      headers: { authorization, accept: "application/json", ...(write ? { "content-type": "application/json" } : {}) },
      body: write ? JSON.stringify({ active: write.active, role: write.role }) : undefined,
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(8000),
    });
    if (!response.ok) return null;
    const result = await response.json() as unknown;
    const rows = write ? [result] : result;
    return Array.isArray(rows) && rows.every(item =>
      item && typeof item.userId === "string" && isId(item.userId) && typeof item.isActive === "boolean" &&
      (item.name === null || typeof item.name === "string") &&
      [null, "manager", "viewer", "operations"].includes(item.role)) ? rows : null;
  } catch {
    return null;
  }
}

export async function brokerageStaffPreparationRequest(id:string,operation:BrokerageStaffPreparationOperation){
  const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
  return requestBrokerageStaffPreparation({
    enabled:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BROKERAGE_STAFF_PROVISIONING_WEB_ENABLED==="true",
    authorization:brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token")),
    apiOrigin:brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development),
    browserOrigin:h.get("origin"),configuredBrowserOrigin:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN,
  },id,operation);
}

export async function employeeAgreementGrantRequest(id:string,operation:EmployeeAgreementOperation){
 const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
 return requestEmployeeAgreementGrant({
   enabled:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_AGREEMENTS_WEB_ENABLED==="true",
   authorization:brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token")),
   apiOrigin:brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development),
   browserOrigin:h.get("origin"),configuredBrowserOrigin:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN,
 },id,operation);
}

export async function employeeIssuerRoleRequest(id:string,operation:EmployeeIssuerRoleOperation){
 const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
 return requestEmployeeIssuerRole({
   enabled:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_ROLE_WEB_ENABLED==="true",
   authorization:brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token")),
   apiOrigin:brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development),
   browserOrigin:h.get("origin"),configuredBrowserOrigin:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN,
 },id,operation);
}


export async function employeeProfitGrantRequest(id:string,operation:EmployeeProfitOperation){
 const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
 return requestEmployeeProfitGrant({
   enabled:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED==="true"&&process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED==="true",
   authorization:brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token")),
   apiOrigin:brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development),
   browserOrigin:h.get("origin"),configuredBrowserOrigin:process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN,
 },id,operation);
}
