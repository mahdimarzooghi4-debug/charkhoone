import {createCustomerReportXlsx} from "./customerReportXlsx";
import {confirmedPaymentReportKind,parseConfirmedPaymentExport,type ConfirmedPaymentScope} from "./confirmedPaymentData";
export function confirmedPaymentReportError(status:number):Response{
  const message=status===409?"تعداد نتایج از ظرفیت یک گزارش بیشتر است؛ خروجی ناقص ایجاد نشد.":"گزارش در دسترس نیست یا دسترسی آن تأیید نشد.";
  return new Response(message,{status,headers:{"Content-Type":"text/plain; charset=utf-8","Cache-Control":"private, no-store","X-Content-Type-Options":"nosniff"}});
}
export function confirmedPaymentDownload(raw:unknown,scope:ConfirmedPaymentScope,scopeId:string|null):Response{
  const rows=parseConfirmedPaymentExport(raw,scope,scopeId);
  if(!rows)return confirmedPaymentReportError(502);
  const bytes=createCustomerReportXlsx({kind:scope==="admin"?"admin":"partner",title:"سوابق پرداخت‌های تأییدشده",
    scope:"تمام گردش‌های تأییدشده و مجاز این حساب؛ بدون مستندات در انتظار تطبیق",
    headers:["مرجع پرونده یا رضایت","شناسه قرارداد","نوع پرداخت","مبدأ","مقصد","مبلغ به ریال","زمان تأیید"],rows},
    new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date()));
  return new Response(bytes,{headers:{"Content-Type":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    "Content-Disposition":'attachment; filename="'+confirmedPaymentReportKind(scope)+'.xlsx"',"Cache-Control":"private, no-store","X-Content-Type-Options":"nosniff"}});
}
