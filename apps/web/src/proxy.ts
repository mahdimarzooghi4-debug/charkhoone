import { NextRequest, NextResponse } from "next/server";
import { isAdminLoginPath, mayEnterAdminRoute, parseAdminPanelAccess, type AdminPanelAccess } from "@/lib/adminRoutePolicy";

async function readContext(request: NextRequest): Promise<AdminPanelAccess> {
  const authorization = request.headers.get("authorization")?.trim();
  if (!authorization || !/^Bearer\s+\S+$/i.test(authorization)) return { mode: "denied" };
  try {
    const base = new URL(process.env.CHARKHOONE_API_BASE_URL?.trim() ?? "");
    if ((base.protocol !== "http:" && base.protocol !== "https:") || base.username || base.password ||
        base.pathname !== "/" || base.search || base.hash) return { mode: "denied" };
    const response = await fetch(new URL("/api/v1/internal-staff/directories/panel-access", base), {
      method: "GET", headers: { authorization, accept: "application/json" }, cache: "no-store", redirect: "error"
    });
    if (!response.ok) return { mode: "denied" };
    return parseAdminPanelAccess(await response.json());
  } catch { return { mode: "denied" }; }
}

export async function proxy(request: NextRequest) {
  // Default off; the existing platform-admin-only ingress must remain in place.
  if (process.env.CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED !== "true") return NextResponse.next();
  // Never run scoped access against preview fixtures or open a preview fallback.
  if (process.env.CHARKHOONE_ADMIN_PREVIEW_MODE?.trim().toLowerCase() === "true")
    return new NextResponse(null, { status: 503, headers: { "cache-control": "no-store" } });
  const path = request.nextUrl.pathname;
  if (isAdminLoginPath(path) && (request.method === "GET" || request.method === "HEAD")) return NextResponse.next();
  const access = await readContext(request);
  if (!mayEnterAdminRoute(access, path, request.method))
    return new NextResponse(null, { status: 403, headers: { "cache-control": "no-store" } });
  const response = NextResponse.next();
  response.headers.set("cache-control", "private, no-store");
  return response;
}

export const config = { matcher: ["/admin", "/admin/:path*"] };
