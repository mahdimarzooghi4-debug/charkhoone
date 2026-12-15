import { NextRequest, NextResponse } from "next/server";
import { readAdminPanelAccess } from "@/lib/adminPanelAccess";
import { isAdminPreviewMode, pilotApiRequest, PilotApiError } from "@/lib/pilotOperations";

const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

function redirectResult(request: NextRequest, result: "updated" | "error", code?: string) {
  const target = new URL("/admin/users", request.url);
  target.searchParams.set("result", result);
  if (code) target.searchParams.set("code", code);
  return NextResponse.redirect(target, 303);
}

export async function POST(
  request: NextRequest,
  context: { params: Promise<{ id: string }> },
) {
  const { id } = await context.params;
  if (!guidPattern.test(id)) {
    return redirectResult(request, "error", "identity_user_id_invalid");
  }
  if (request.headers.get("origin") !== request.nextUrl.origin) {
    return redirectResult(request, "error", "admin_user_origin_rejected");
  }
  if (isAdminPreviewMode()) {
    return redirectResult(request, "error", "preview_mode_is_read_only");
  }

  if ((await readAdminPanelAccess()).mode !== "admin")
    return new NextResponse(null, { status: 403 });
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null, { status: 400 }); }
  if ([...form.keys()].some(key => key !== "enabled") || form.getAll("enabled").length !== 1)
    return new NextResponse(null, { status: 400 });
  const enabled = form.get("enabled");
  if (enabled !== "true" && enabled !== "false") {
    return redirectResult(request, "error", "user_enabled_value_invalid");
  }

  try {
    await pilotApiRequest(
      `/api/v1/admin/users/${encodeURIComponent(id)}/enabled`,
      {
        method: "PATCH",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ enabled: enabled === "true" }),
      },
    );
    return redirectResult(request, "updated");
  } catch (error) {
    return redirectResult(
      request,
      "error",
      error instanceof PilotApiError ? error.code : "admin_user_status_update_failed",
    );
  }
}
