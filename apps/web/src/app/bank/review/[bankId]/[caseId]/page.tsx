import { headers } from "next/headers";
import { notFound, redirect } from "next/navigation";
import { reviewRequest, validReviewRoute } from "./reviewApi";
import styles from "./review.module.css";

export const dynamic = "force-dynamic";

const statusCopy = {
  pending: "در انتظار بررسی",
  valid: "کد معتبر است",
  returned_for_correction: "برگشت برای اصلاح",
  unavailable: "در انتظار نتیجهٔ استعلام",
};
const reasonCopy: Readonly<Record<string, string>> = {
  registry_not_found: "کد در مرجع استعلام پیدا نشد.",
  record_mismatch: "کد با نتیجهٔ استعلام مطابقت ندارد.",
  registry_unavailable: "سامانهٔ استعلام در دسترس نبود.",
  inquiry_inconclusive: "استعلام نتیجهٔ قطعی نداشت.",
};

export default async function BankContractReviewPage({ params, searchParams }: {
  params: Promise<{ bankId: string; caseId: string }>;
  searchParams: Promise<{ error?: string }>;
}) {
  const { bankId, caseId } = await params;
  if (!validReviewRoute(bankId, caseId)) notFound();
  const review = await reviewRequest(bankId, caseId);
  if (!review) notFound();
  const path = `/bank/review/${encodeURIComponent(bankId)}/${caseId}`;
  const error = (await searchParams).error === "1";
  const trackingCode = review.trackingCode;
  const reviewRevision = review.reviewRevision;
  const formatted = trackingCode.replace(/[0-9]/gu, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]);
  const officialUrl = `https://khodnevis.mrud.ir/inquiry/?tracking_code=${trackingCode}`;

  async function recordInquiry(form: FormData) {
    "use server";
    // Require a configured same-origin form submission in addition to Next's
    // Server Action origin validation. Never accept caller-supplied identity.
    const request = await headers();
    const publicOrigin = process.env.CHARKHOONE_BANK_REVIEW_WEB_ORIGIN;
    if (!publicOrigin || request.get("origin") !== publicOrigin) notFound();
    const source = form.get("source");
    const result = form.get("result");
    const reasonChoice = form.get("reason");
    if (source !== "registry_web" && source !== "bank_connected") redirect(path + "?error=1");
    if (result !== "yes" && result !== "no" && result !== "waiting") redirect(path + "?error=1");
    if (result === "no" && reasonChoice !== "registry_not_found" && reasonChoice !== "record_mismatch")
      redirect(path + "?error=1");
    const saved = await reviewRequest(bankId, caseId, {
      trackingCode,
      reviewRevision,
      checkedOfficialInquiry: true,
      source,
      decision: result === "yes" ? "valid" : result === "no" ? "returned_for_correction" : "unavailable",
      reason: result === "yes" ? null : result === "no" ? reasonChoice : "inquiry_inconclusive",
    });
    redirect(saved ? path : path + "?error=1");
  }

  return <main className={styles.review} dir="rtl">
    <section className={styles.card}>
      <p className={styles.kicker}>پنل واقعی تسهیلات بانک</p>
      <h1>استعلام کد رهگیری قرارداد</h1>
      <dl className={styles.summary}>
        <div><dt>کد رهگیری</dt><dd><bdi dir="ltr">{formatted}</bdi></dd></div>
        <div><dt>نتیجهٔ استعلام کد</dt><dd>{statusCopy[review.status]}</dd></div>
        <div><dt>تطبیق مستقل پرونده</dt><dd>{review.independentBindingReady ? "انجام شده" : "در انتظار تطبیق"}</dd></div>
      </dl>
      {review.reason && reasonCopy[review.reason] ? <p role="status">{reasonCopy[review.reason]}</p> : null}
      <p>استعلام را در خودنویس یا سامانهٔ متصل بانک انجام دهید. ثبت «بله» فقط نتیجهٔ بررسی کد را ذخیره می‌کند؛ پرداختی انجام نمی‌شود.</p>
      <a href={officialUrl} target="_blank" rel="noopener noreferrer" referrerPolicy="no-referrer">رفتن به استعلام رسمی خودنویس</a>
      {error && <p role="alert">نتیجه ثبت نشد. منبع و دلیل را بررسی کنید یا وضعیت تازهٔ پرونده را دوباره ببینید.</p>}
      {review.status !== "valid" && review.status !== "returned_for_correction" && <form action={recordInquiry} className={styles.form}>
        <label>منبع استعلام
          <select name="source" required defaultValue="">
            <option value="" disabled>انتخاب کنید</option>
            <option value="registry_web">وب‌سایت خودنویس</option>
            <option value="bank_connected">سامانهٔ متصل بانک</option>
          </select>
        </label>
        <label>دلیل، فقط برای پاسخ «خیر»
          <select name="reason" defaultValue="">
            <option value="">انتخاب دلیل</option>
            <option value="registry_not_found">کد پیدا نشد</option>
            <option value="record_mismatch">نتیجه با کد پرونده مطابقت ندارد</option>
          </select>
        </label>
        <p>کد رهگیری معتبر است؟</p>
        <div className={styles.buttons}>
          <button type="submit" name="result" value="yes">بله، معتبر است</button>
          <button type="submit" name="result" value="no">خیر، برگشت برای اصلاح</button>
          <button type="submit" name="result" value="waiting">هنوز نتیجه‌ای ندارم</button>
        </div>
      </form>}
    </section>
  </main>;
}
