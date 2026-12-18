import { NextRequest, NextResponse } from "next/server";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

const extensions: Record<string,string> = {"application/pdf":"pdf","image/png":"png","image/jpeg":"jpg"};

export async function GET(request: NextRequest, context: {params: Promise<{id:string}>}) {
  if (isAdminPreviewMode()) return new NextResponse(null,{status:404});
  const auth = request.headers.get("authorization");
  if (!auth) return new NextResponse(null,{status:401});
  const {id} = await context.params;
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)) return new NextResponse(null,{status:400});
  try {
    const data = await pilotApiRequest<{mime:string;contentBase64:string}>(`/api/v1/pilot/manual-payments/${id}/receipt`,{},auth);
    const extension = extensions[data.mime];
    if (!extension || typeof data.contentBase64 !== "string" || data.contentBase64.length > 2796204)
      return new NextResponse(null,{status:502});
    const bytes = new Uint8Array(Buffer.from(data.contentBase64,"base64"));
    if (!bytes.length || bytes.length > 2 * 1024 * 1024) return new NextResponse(null,{status:502});
    return new NextResponse(bytes,{headers:{
      "Content-Type":"application/octet-stream","Content-Disposition":`attachment; filename="receipt-${id}.${extension}"`,
      "Cache-Control":"no-store","X-Content-Type-Options":"nosniff","Content-Security-Policy":"default-src 'none'",
    }});
  } catch { return new NextResponse(null,{status:404}); }
}
