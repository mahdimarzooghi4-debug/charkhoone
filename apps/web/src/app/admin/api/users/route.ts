import { NextRequest, NextResponse } from "next/server";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode, pilotApiRequest, PilotApiError } from "@/lib/pilotOperations";

function redirectResult(request: NextRequest, result: "created" | "error", code?: string) {
  const target = new URL("/admin/users", request.url);
  target.searchParams.set("result", result);
  if (code) target.searchParams.set("code", code);
  return NextResponse.redirect(target, 303);
}

export async function POST(request: NextRequest) {
  if (request.headers.get("origin") !== request.nextUrl.origin) {
    return redirectResult(request, "error", "admin_user_origin_rejected");
  }
  if (isAdminPreviewMode()) {
    return redirectResult(request, "error", "preview_mode_is_read_only");
  }

  const access = await readAdminPanelAccess();
  if (access.mode === "denied" || (access.mode === "staff" && !access.operations.canCreateUser))
    return new NextResponse(null, { status: 403 });
  const form = await request.formData();
  const allowedFields = new Set(["username", "email", "firstName", "lastName"]);
  if ([...form.keys()].some(key => !allowedFields.has(key) || form.getAll(key).length !== 1))
    return new NextResponse(null, { status: 400 });
  const read = (key: string) => {
    const value = form.get(key);
    return typeof value === "string" ? value.trim() : "";
  };
  const username = read("username");
  const email = read("email");
  const firstName = read("firstName");
  const lastName = read("lastName");
  if (!username) {
    return redirectResult(request, "error", "user_username_invalid");
  }

  try {
    await pilotApiRequest(
      access.mode === "staff" ? "/api/v1/internal-staff/operations/users/create" : "/api/v1/admin/users",
      {
        method: "POST",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ username, email: email || null, firstName: firstName || null, lastName: lastName || null }),
      },
    );
    return redirectResult(request, "created");
  } catch (error) {
    return redirectResult(
      request,
      "error",
      error instanceof PilotApiError ? error.code : "admin_user_create_failed",
    );
  }
}
