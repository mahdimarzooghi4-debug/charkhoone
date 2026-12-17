import { NextRequest, NextResponse } from "next/server";

// Retired generic account creation. The existing scoped appointment surfaces
// remain available; no form may invoke a generic provider account mutation.
export async function POST(request: NextRequest) {
  if (request.headers.get("origin") !== request.nextUrl.origin)
    return new NextResponse(null, { status: 403 });
  return new NextResponse(null, { status: 409 });
}
