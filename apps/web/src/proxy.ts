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
  const path = request.nextUrl.pathname;
  // Internal implementation routes are only reached by server-side rewrite.
  if (path === "/customer-panel" || path.startsWith("/customer-panel/"))
    return new NextResponse(null, { status: 404, headers: { "cache-control": "no-store" } });
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED === "true") {
    const section = path === "/user/contracts" ? "contracts" :
      path === "/user/contracts/register" ? "register" :
      path === "/user/contracts/register/plans" ? "plans" :
      path === "/user/contracts/register/plans/membership" ? "membership" :
      path === "/user/contracts/register/credit-verification" ? "credit-verification" :
      path === "/user/receive-pay" ? "receive-pay" : path === "/user/account" ? "account" : null;
    if (section) {
      const url = request.nextUrl.clone();
      url.pathname = "/customer-panel/" + section;
      const page = request.nextUrl.searchParams.get("page");
      url.search = "";
      if ((section === "receive-pay" || section === "membership") && page && /^[1-9]\d{0,4}$/.test(page) && Number(page) <= 10000)
        url.searchParams.set("page", page);
      const plansPage = request.nextUrl.searchParams.get("plansPage");
      if (section === "membership" && plansPage && /^[1-9]\d{0,4}$/.test(plansPage) && Number(plansPage) <= 10000)
        url.searchParams.set("plansPage", plansPage);
      // Keep contract selection and confirmation across the internal rewrite.
      // Preserve malformed values too: the live page must reject them rather
      // than silently downgrade to unfiltered history.
      const contractIds = request.nextUrl.searchParams.getAll("contractId");
      if (section === "receive-pay" && contractIds.length > 0) {
        for (const contractId of contractIds) url.searchParams.append("contractId", contractId);
      }
      const confirmations = request.nextUrl.searchParams.getAll("confirmation");
      if (section === "contracts" && confirmations.length > 0) {
        for (const confirmation of confirmations) url.searchParams.append("confirmation", confirmation);
      }
      const response = NextResponse.rewrite(url);
      response.headers.set("cache-control", "private, no-store");
      return response;
    }
    // Never open a fixture subroute from a live session.
    if (path === "/user" || (path.startsWith("/user/") && path !== "/user/home"))
      return NextResponse.redirect(new URL("/user/home", request.url));
    if (path === "/otp-verification" || path.startsWith("/otp-verification/"))
      return NextResponse.redirect(new URL("/login", request.url));
    if (path === "/user/home") {
      const response = NextResponse.next();
      response.headers.set("cache-control", "private, no-store");
      return response;
    }
  }
  if (!path.startsWith("/admin")) return NextResponse.next();
  // Default off; the existing platform-admin-only ingress must remain in place.
  if (process.env.CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED !== "true") return NextResponse.next();
  // Never run scoped access against preview fixtures or open a preview fallback.
  if (process.env.CHARKHOONE_ADMIN_PREVIEW_MODE?.trim().toLowerCase() === "true")
    return new NextResponse(null, { status: 503, headers: { "cache-control": "no-store" } });
  if (isAdminLoginPath(path) && (request.method === "GET" || request.method === "HEAD")) return NextResponse.next();
  const access = await readContext(request);
  if (!mayEnterAdminRoute(access, path, request.method))
    return new NextResponse(null, { status: 403, headers: { "cache-control": "no-store" } });
  const response = NextResponse.next();
  response.headers.set("cache-control", "private, no-store");
  return response;
}

export const config = { matcher: ["/admin", "/admin/:path*", "/user", "/user/:path*", "/otp-verification", "/otp-verification/:path*", "/customer-panel", "/customer-panel/:path*"] };
