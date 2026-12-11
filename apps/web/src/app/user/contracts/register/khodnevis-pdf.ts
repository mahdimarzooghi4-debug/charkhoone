import { extractKhodnevisFields, type TextPiece } from "./khodnevis-fields";

const MAX_PDF_BYTES = 5 * 1024 * 1024;

export async function readContractPdf(file: File) {
  if (!/\.pdf$/iu.test(file.name) || (file.type && file.type !== "application/pdf") ||
    file.size < 8 || file.size > MAX_PDF_BYTES) {
    throw new Error("فقط PDF اصلی خودنویس تا ۵ مگابایت قابل انتخاب است.");
  }
  const data = new Uint8Array(await file.arrayBuffer());
  if (new TextDecoder().decode(data.subarray(0, 5)) !== "%PDF-") {
    throw new Error("فایل انتخاب‌شده PDF معتبر نیست.");
  }
  const { getDocument, GlobalWorkerOptions } = await import("pdfjs-dist");
  GlobalWorkerOptions.workerSrc = new URL("pdfjs-dist/build/pdf.worker.min.mjs", import.meta.url).toString();
  const task = getDocument({ data, stopAtErrors: true });
  const timer = setTimeout(() => { void task.destroy(); }, 12000);
  try {
    const document = await task.promise;
    if (document.numPages < 2 || document.numPages > 12) throw new Error("template");
    const pages: TextPiece[][] = [];
    for (let i = 1; i <= 2; i++) {
      const page = await document.getPage(i);
      if (page.rotate !== 0) throw new Error("template");
      const content = await page.getTextContent();
      if (content.items.length > 20000) throw new Error("template");
      pages.push(content.items.flatMap(item => "str" in item ? [{
        text: item.str, x: item.transform[4], y: item.transform[5], width: item.width,
      }] : []));
    }
    return extractKhodnevisFields(pages, { webReview: true });
  } catch {
    throw new Error("متن یا قالب فایل قابل خواندن نیست. PDF اصلی خودنویس را انتخاب کنید؛ عکس یا اسکن پذیرفته نمی‌شود.");
  } finally {
    clearTimeout(timer);
    await task.destroy().catch(() => undefined);
  }
}
