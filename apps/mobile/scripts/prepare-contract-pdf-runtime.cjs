const fs = require("node:fs");
const path = require("node:path");
const ts = require("typescript");

const mobile = path.resolve(__dirname, "..");
const readPdfModule = file => fs.readFileSync(require.resolve("pdfjs-dist/legacy/build/" + file), "utf8");
const policy = "default-src 'none'; script-src 'unsafe-inline' blob:; worker-src blob:; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'";
const fields = fs.readFileSync(path.resolve(mobile, "../web/src/app/user/contracts/register/khodnevis-fields.ts"), "utf8");
const compiled = ts.transpileModule(fields, {
  compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
}).outputText;
const json = value => JSON.stringify(value).replace(/</g, "\\u003c");
const screen = `<!doctype html><html dir="rtl" lang="fa"><head charset="utf-8">
<meta charset="UTF-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="${policy}">
<style>body{margin:0;padding:12px;background:#fff;color:#172528;font:15px system-ui}
label{display:block;font-weight:bold;margin-bottom:8px}
#contract-pdf{position:absolute;width:1px;height:1px;overflow:hidden;opacity:0}
.pick{box-sizing:border-box;width:100%;padding:11px;text-align:center;border:1px solid #0d3b36;border-radius:10px;color:#0d3b36;cursor:pointer}
#contract-pdf:focus-visible + .pick{outline:3px solid #ff8a00;outline-offset:2px}
#contract-pdf:disabled + .pick{opacity:.5;cursor:default}
#file-name{overflow-wrap:anywhere;font-size:13px;margin:8px 0;color:#374151}
button{margin-top:8px;width:100%;font:inherit;font-weight:bold;border:0;border-radius:10px;padding:12px;background:#0d3b36;color:white}
button:disabled{opacity:.6}p{margin:10px 0;line-height:1.55}</style></head>
<body><input id="contract-pdf" type="file" accept=".pdf,application/pdf">
<label class="pick" for="contract-pdf">انتخاب فایل PDF قرارداد</label>
<p id="file-name" aria-live="polite">هنوز فایلی انتخاب نشده است.</p>
<button id="read-pdf" type="button" disabled>خواندن فایل و ادامه</button>
<p id="status" role="status">حداکثر ۵ مگابایت؛ عکس و اسکن پذیرفته نمی‌شود.</p>
<script>
const input = document.getElementById("contract-pdf");
const action = document.getElementById("read-pdf");
const status = document.getElementById("status");
const fileName = document.getElementById("file-name");
input.onchange = () => {
  const file = input.files?.[0];
  action.disabled = !file;
  fileName.textContent = file ? file.name.slice(0,160).replace(/[0-9٠-٩]/gu, d => String.fromCharCode(1776 + (d.charCodeAt(0) >= 1632 ? d.charCodeAt(0) - 1632 : d.charCodeAt(0) - 48))) : "هنوز فایلی انتخاب نشده است.";
  status.textContent = "حداکثر ۵ مگابایت؛ عکس و اسکن پذیرفته نمی‌شود.";
};
const post = (value) => window.ReactNativeWebView?.postMessage(JSON.stringify(value));
const exports = {};
${compiled}
const makeModule = text => URL.createObjectURL(new Blob([text], {type:"text/javascript"}));
const libSource = ${json(readPdfModule("pdf.min.mjs"))};
const workerSource = ${json(readPdfModule("pdf.worker.min.mjs"))};
action.onclick = async () => {
  const file = input.files?.[0];
  if (!file || !/\\.pdf$/iu.test(file.name) || (file.type && file.type !== "application/pdf") || file.size < 8 || file.size > 5 * 1024 * 1024) {
    status.textContent = "PDF اصلی خودنویس را انتخاب کنید؛ حداکثر ۵ مگابایت."; return;
  }
  action.disabled = true; input.disabled = true; status.textContent = "در حال خواندن فایل…";
  let libraryUrl, workerUrl, task, timer;
  try {
    const data = new Uint8Array(await file.arrayBuffer());
    if (new TextDecoder().decode(data.subarray(0,5)) !== "%PDF-") throw Error("not_pdf");
    libraryUrl = makeModule(libSource); workerUrl = makeModule(workerSource);
    const pdf = await import(libraryUrl);
    pdf.GlobalWorkerOptions.workerSrc = workerUrl;
    task = pdf.getDocument({data,stopAtErrors:true});
    timer = setTimeout(() => {void task.destroy().catch(() => undefined)}, 12000);
    const doc = await task.promise;
    if (doc.numPages < 2 || doc.numPages > 12) throw Error("template");
    const pages = [];
    for(let i=1;i<=2;i++){
      const page = await doc.getPage(i);
      if(page.rotate !== 0) throw Error("template");
      const content = await page.getTextContent();
      if(content.items.length > 20000) throw Error("template");
      pages.push(content.items.flatMap(item => "str" in item ? [{
        text:item.str,x:item.transform[4],y:item.transform[5],width:item.width
      }] : []));
    }
    const fields = exports.extractKhodnevisFields(pages);
    input.value = "";
    fileName.textContent = "اطلاعات برای بازبینی آماده شد.";
    post({kind:"contract-pdf-draft",fields});
    status.textContent = "اطلاعات برای بازبینی آماده شد.";
  } catch {
    status.textContent = "این فایل قابل خواندن نیست. PDF اصلی خودنویس را انتخاب کنید.";
  } finally {
    clearTimeout(timer);
    if(task) await task.destroy().catch(() => undefined);
    if(libraryUrl) URL.revokeObjectURL(libraryUrl);
    if(workerUrl) URL.revokeObjectURL(workerUrl);
    action.disabled = !input.files?.length; input.disabled = false;
  }
};
</script></body></html>`;
const output = path.join(mobile, "src/pdf/generated");
fs.mkdirSync(output, {recursive:true});
fs.writeFileSync(path.join(output, "contractPdfPage.js"), "module.exports = " + JSON.stringify(screen) + ";\n");
