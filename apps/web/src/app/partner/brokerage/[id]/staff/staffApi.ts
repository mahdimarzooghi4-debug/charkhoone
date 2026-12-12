import "server-only";
import { headers } from "next/headers";

export const isId = (value: string) => /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(value);
export type ScopedStaff = { userId: string; name: string | null; role: "manager" | "viewer" | "operations" | null; isActive: boolean };
type StaffUpdate = { userId: string; active: boolean; role?: "viewer" | "operations" };

export async function staffRequest(id: string, write?: StaffUpdate): Promise<ScopedStaff[] | null> {
  if (process.env.CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED !== "true" || !isId(id) ||
      (write && !isId(write.userId))) return null;
  const authorization = (await headers()).get("authorization");
  if (!authorization || !/^Bearer [\w.-]+$/iu.test(authorization)) return null;
  let origin: URL;
  try { origin = new URL(process.env.CHARKHOONE_API_BASE_URL ?? ""); } catch { return null; }
  if (origin.username || origin.password || origin.search || origin.hash || origin.pathname !== "/" ||
      (origin.protocol !== "https:" &&
        !(process.env.NODE_ENV === "development" && origin.protocol === "http:" &&
          ["localhost", "127.0.0.1"].includes(origin.hostname)))) return null;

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
