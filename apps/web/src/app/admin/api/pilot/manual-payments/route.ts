import { NextRequest, NextResponse } from "next/server";
import { isAdminPreviewMode, pilotApiRequest } from "@/lib/pilotOperations";

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const digits = (s: string) => s.replace(/[۰-۹]/g, c => String("۰۱۲۳۴۵۶۷۸۹".indexOf(c))).replace(/[٠-٩]/g, c => String("٠١٢٣٤٥٦٧٨٩".indexOf(c)));
const keys = ["id","paymentType","targetKind","targetId","issuerBankId","bankReference","amountRial","paidAtLocal","method","reason","receipt"];

export async function POST(request: NextRequest) {
  const configured = process.env.CHARKHOONE_ADMIN_MANUAL_PAYMENT_ORIGIN;
  let origin: URL;
  try { origin = new URL(configured ?? ""); } catch { return new NextResponse(null, {status:503}); }
  if (origin.protocol !== "https:" || origin.origin !== configured || request.headers.get("origin") !== origin.origin)
    return new NextResponse(null, {status:403});
  if (isAdminPreviewMode()) return new NextResponse(null, {status:404});
  const auth = request.headers.get("authorization");
  if (!auth) return new NextResponse(null, {status:401});
  const length = Number(request.headers.get("content-length"));
  if (!Number.isSafeInteger(length) || length <= 0 || length > 2_120_000) return new NextResponse(null, {status:413});
  let form: FormData;
  try { form = await request.formData(); } catch { return new NextResponse(null, {status:400}); }
  if ([...form.keys()].some(k => !keys.includes(k) || form.getAll(k).length !== 1) || keys.some(k => !form.has(k)))
    return new NextResponse(null, {status:400});
  const get = (key: string) => {const v = form.get(key); return typeof v === "string" ? v.trim() : "";};
  const id = get("id"), targetId = get("targetId"), issuerBankId = get("issuerBankId");
  if (![id,targetId,issuerBankId].every(v => guid.test(v))) return new NextResponse(null, {status:400});
  const target = new URL("/admin/payments/manual", origin);
  target.searchParams.set("requestId", id);
  if (["case","banks","organizations","brokerages"].includes(get("targetKind"))) target.searchParams.set("targetKind",get("targetKind"));
  const receipt = form.get("receipt");
  if (!(receipt instanceof File) || receipt.size < 1 || receipt.size > 2 * 1024 * 1024) {
    target.searchParams.set("result","error"); return NextResponse.redirect(target,303);
  }
  try {
    const recorded = await pilotApiRequest<{id:string;status:string}>("/api/v1/pilot/manual-payments", {method:"POST",
      headers:{"content-type":"application/json"}, body:JSON.stringify({
        id, targetId, issuerBankId, paymentType:get("paymentType"), targetKind:get("targetKind"),
        bankReference:digits(get("bankReference")), amountRial:digits(get("amountRial")).replace("٫","."),
        paidAtLocal:get("paidAtLocal"), method:get("method"), reason:get("reason"),
        receiptBase64:Buffer.from(await receipt.arrayBuffer()).toString("base64"),
      })}, auth);
    if (recorded.id.toLowerCase() !== id.toLowerCase() || recorded.status !== "PendingReconciliation") throw new Error("Unconfirmed evidence");
    target.searchParams.delete("requestId");
    target.searchParams.set("recordedId",id);
    target.searchParams.set("result","recorded");
  } catch {
    target.searchParams.set("result","error");
  }
  return NextResponse.redirect(target,303);
}
