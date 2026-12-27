import { NextRequest, NextResponse } from "next/server";
import { mayExposeBankFixture } from "@/lib/bankIngressAuthorization";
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
  if ((path === "/organization" || path.startsWith("/organization/")) && !mayExposeBankFixture(process.env.NODE_ENV,process.env.CHARKHOONE_ORGANIZATION_PREVIEW_ENABLED)) { const target=request.nextUrl.clone();target.pathname="/partner/organization";target.search="";const response=NextResponse.redirect(target,303);response.headers.set("cache-control","private, no-store");return response; }

  if ((path === "/brokerage" || path.startsWith("/brokerage/")) && !mayExposeBankFixture(process.env.NODE_ENV,process.env.CHARKHOONE_BROKERAGE_PREVIEW_ENABLED)) {
    const target=request.nextUrl.clone();target.pathname="/partner/brokerage";target.search="";
    const response=NextResponse.redirect(target,303);response.headers.set("cache-control","private, no-store");return response;
  }

  if ((path === "/bank" || path.startsWith("/bank/")) &&
      !mayExposeBankFixture(process.env.NODE_ENV, process.env.CHARKHOONE_BANK_PREVIEW_ENABLED)) {
    const target = request.nextUrl.clone();
    target.pathname = "/partner/bank";
    target.search = "";
    const response = NextResponse.redirect(target, 303);
    response.headers.set("cache-control", "private, no-store");
    return response;
  }

  // Internal implementation components are not public routes.
  if (path === "/customer-panel" || path.startsWith("/customer-panel/"))
    return new NextResponse(null, { status: 404, headers: { "cache-control": "no-store" } });
  if (path === "/user/receive-pay/bound-contribution-request") {
    if(request.method!=="POST"||process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED!=="true"||process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED!=="true")
      return new NextResponse(null,{status:404,headers:{"cache-control":"private, no-store"}});
    const response=NextResponse.next();response.headers.set("cache-control","private, no-store");return response;
  }
  if (path === "/user/receive-pay/structured-collection-request") {
    if (request.method !== "POST" || process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED !== "true" || process.env.CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ENABLED !== "true")
      return new NextResponse(null, { status: 404, headers: { "cache-control": "private, no-store" } });
    const response=NextResponse.next();
    response.headers.set("cache-control","private, no-store");
    return response;
  }
  if (process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED === "true") {
    const section = path === "/user/calculator" ? "calculator" :
      path === "/user/properties" ? "properties" :
      path === "/user/contracts" ? "contracts" :
      path === "/user/contracts/register" ? "register" :
      path === "/user/contracts/register/plans" ? "plans" :
      path === "/user/contracts/register/plans/membership" ? "membership" :
      path === "/user/contracts/register/credit-verification" ? "credit-verification" :
      path === "/user/receive-pay" ? "receive-pay" : path === "/user/account" ? "account" : null;
    if (section) {
      // Real routes render the shared server component directly; no host-dependent
      // internal rewrite or second middleware traversal. Preserve query values as-is.
      const response = NextResponse.next();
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

export const config = { matcher: ["/organization", "/organization/:path*", "/brokerage", "/brokerage/:path*", "/bank", "/bank/:path*", "/admin", "/admin/:path*", "/user", "/user/:path*", "/otp-verification", "/otp-verification/:path*", "/customer-panel", "/customer-panel/:path*"] };
