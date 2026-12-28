import {createCustomerReportXlsx,type CustomerReport} from "./customerReportXlsx";
import {applicationLabels,planLabels} from "./bankReadSummary";
import {formatPaymentStatus,formatPaymentKind} from "./adminPaymentLabels";
import {formatCaseStatus,formatCaseOperation} from "./adminCaseLabels";
import {mapBrokerageProfitReportRow} from "./brokerageProfitData";

export type ScopedReportKind="bank-plans"|"bank-requests"|"bank-funding"|"brokerage-agreements"|"brokerage-evidence"|"admin-payments"|"admin-cases"|"admin-users"|"admin-revenue"|"admin-settlement-normal"|"admin-settlement-cancellation"|"organization-plans"|"organization-evidence"|"bank-staff"|"organization-staff"|"brokerage-staff"|"brokerage-resources"|"brokerage-monthly-profits";
const defs:Record<ScopedReportKind,{title:string;headers:string[]}>={
 "bank-staff":{title:"فهرست کارکنان معرفی‌شده بانک",headers:["نام","نوع عضویت","زمان معرفی"]},
 "organization-staff":{title:"فهرست کارکنان معرفی‌شده سازمان",headers:["نام","نوع عضویت","زمان معرفی"]},
 "brokerage-staff":{title:"کارکنان کارگزاری",headers:["نام","نقش","وضعیت"]},
 "organization-plans":{title:"طرح‌های بانکی مجاز سازمان",headers:["بانک","نام طرح","نسخه","مدت (ماه)","شرایط طرح"]},
 "organization-evidence":{title:"مستندات پرداخت سازمان",headers:["بانک رسید","مرجع پوشیده","مبلغ (ریال)","زمان انتقال","زمان ثبت","وضعیت مستند"]},
 "bank-plans":{title:"فهرست طرح‌های بانک",headers:["نام طرح","نسخه","نوع","وضعیت","مدت (ماه)","شرایط طرح","تعداد درخواست"]},
 "bank-requests":{title:"درخواست‌های رسیده به بانک",headers:["نام طرح","نسخه","زمان ثبت","وضعیت"]},
 "bank-funding":{title:"سوابق مستند پرداخت سهم بانک",headers:["مرجع پوشیده","مبلغ (ریال)","زمان انتقال","زمان ثبت","وضعیت مستند"]},
 "brokerage-agreements":{title:"توافق‌های منابع و سود کارگزاری",headers:["مرجع پوشیده","درصد توافق","تاریخ شروع","تاریخ پایان"]},
 "brokerage-resources":{title:"گردش تأییدشده منابع کارگزاری",headers:["شناسه پرونده","شناسه قرارداد","نوع گردش","مبدأ","مقصد","مبلغ به ریال","زمان تأیید"]},
 "brokerage-monthly-profits":{title:"عملکرد و پرداخت سود ماهانه کارگزاری",headers:["سال شمسی","ماه شمسی","سود یا زیان به ریال","بازده اعلام‌شده (درصد)","ورود منابع ثبت‌شده به ریال","بازگشت ثبت‌شده به ریال","خالص گردش ثبت‌شده به ریال","زمان گزارش","وضعیت درخواست پرداخت","سود پرداخت‌شده تأییدشده به ریال"]},
 "brokerage-evidence":{title:"مستندات دریافت و پرداخت کارگزاری",headers:["نوع","طرف مقابل","بانک رسید","مرجع پوشیده","مبلغ (ریال)","زمان عملیات","وضعیت مستند"]},
 "admin-payments":{title:"فهرست دستورهای پرداخت",headers:["مرجع پوشیده دستور","مرجع پوشیده قرارداد","نوع","ماه","مبلغ (ریال)","وضعیت","نتیجه بررسی","سررسید","آخرین تغییر"]},
 "admin-cases":{title:"فهرست پرونده‌ها",headers:["مرجع پوشیده پرونده","مرجع پوشیده قرارداد","وضعیت پرونده","وضعیت قرارداد","اعتبارسنجی","تأیید بانک","تثبیت اصل سرمایه","سهم مستأجر","اقدام پیشنهادی","آخرین تغییر"]},
 "admin-users":{title:"فهرست کاربران",headers:["نام نمایشی","شناسه پوشیده","نقش","وضعیت حساب","تاریخ ایجاد"]},
 "admin-revenue":{title:"سوابق درآمد ثبت‌شده چارخونه",headers:["منبع درآمد","مرجع پوشیده سند","نوع سند","خالص مبلغ (ریال)","تاریخ","وضعیت"]},
 "admin-settlement-normal":{title:"سوابق تسویه پایان قرارداد",headers:["مرجع پوشیده قرارداد","اصل سرمایه بانک (ریال)","وضعیت بانک","سند بانک","مانده مستأجر (ریال)","وضعیت مستأجر","سند مستأجر","آخرین تغییر"]},
 "admin-settlement-cancellation":{title:"سوابق تسویه ابطال قرارداد",headers:["مرجع پوشیده قرارداد","اصل سرمایه بانک (ریال)","وضعیت بانک","سند بانک","تسویه مالک (ریال)","وضعیت مالک","سند مالک","آخرین تغییر"]},
};
const inputWidths:Record<ScopedReportKind,number>={"brokerage-resources":7,"brokerage-monthly-profits":10,"bank-staff":2,"organization-staff":2,"brokerage-staff":3,"organization-plans":5,"organization-evidence":6,"bank-plans":7,"bank-requests":4,"bank-funding":5,"brokerage-agreements":4,"brokerage-evidence":7,"admin-payments":9,"admin-cases":10,"admin-users":7,"admin-revenue":6,"admin-settlement-normal":8,"admin-settlement-cancellation":8};
const cap=(kind:ScopedReportKind)=>kind==="bank-plans"||kind==="admin-settlement-cancellation"?250:kind==="admin-users"?100:10000;
const object=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const faDate=(s:string)=>new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeStyle:"short",timeZone:"Asia/Tehran"}).format(new Date(s));
const isoDate=(s:string)=>/^\d{4}-\d{2}-\d{2}T/.test(s)&&Number.isFinite(Date.parse(s))?faDate(s):null;
const day=(s:string)=>/^\d{4}-\d{2}-\d{2}$/.test(s)&&Number.isFinite(Date.parse(s+"T00:00:00Z"))&&new Date(s+"T00:00:00Z").toISOString().slice(0,10)===s?new Intl.DateTimeFormat("fa-IR-u-ca-persian",{dateStyle:"short",timeZone:"UTC"}).format(new Date(s+"T00:00:00Z")):null;
const amount=(s:string)=>/^-?[0-9]{1,20}(?:\.[0-9]{1,4})?$/.test(s)?s:null;
const natural=(s:string)=>/^[0-9]{1,18}$/.test(s)?s:null;
const masked=(s:string)=>/^••••.{0,4}$/u.test(s)?s:"••••";
const maskedGuid=(s:string)=>/^••••[0-9a-f]{8}$/i.test(s)?s:null;
// Do not preserve email, raw national/mobile or bank account numbers, GUIDs or digests
// embedded in display fields; formula safety is enforced independently by inline strings.
const clean=(s:string)=>s.replace(/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/g," ").replace(/[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}/gi,"••••").replace(/\b[a-f0-9]{32,64}\b/gi,"••••").replace(/[^\s@]+@[^\s@]+/g,"••••").replace(/(?:[0-9۰-۹٠-٩][ ()+-]*){10,}/gu,"••••").trim()||"—";
const validName=(s:string)=>s.length<=160&&/^\p{L}[\p{L}\p{M} .‌'’\-]*$/u.test(s.trim())?s.trim():null;
const status=(s:string,labels:Record<string,string>)=>Object.hasOwn(labels,s)?labels[s]:null;
const roles:Record<string,string>={current:"حساب مدیر جاری","platform-admin":"مدیر چارخونه",customer:"مشتری","internal-staff":"کارمند چارخونه","bank-manager":"مدیر بانک","bank-staff":"کارمند بانک","brokerage-manager":"مدیر کارگزاری","brokerage-staff":"کارمند کارگزاری","organization-manager":"مدیر سازمان","organization-staff":"کارمند سازمان"};
const role=(s:string)=>Object.hasOwn(roles,s)?roles[s]:"نقش تأیید نشده";
const sources:Record<string,string>={"platform-revenue-membership":"حق عضویت مستأجر","platform-revenue-owner-fee":"کارمزد مالک","platform-revenue-bank-fee":"سهم از بانک","platform-revenue-brokerage-share":"سهم از کارگزاری"};
const settlementStatus:Record<string,string>={NotRequired:"نیاز نیست",Pending:"در انتظار",Unknown:"نامشخص",Failed:"ناموفق",Succeeded:"موفق",Completed:"تکمیل‌شده",Confirmed:"تأییدشده"};
const journal=(s:string)=>s==="recorded"?"ثبت‌شده":s===""?"ثبت نشده":null;
function map(kind:ScopedReportKind,r:string[]):(string|null)[]{
 switch(kind){
 case "brokerage-resources":case "brokerage-monthly-profits":return mapBrokerageProfitReportRow(kind,r)??[];
 case "bank-staff":case "organization-staff":return [validName(r[0])??"نام ثبت نشده",kind==="bank-staff"?"کارمند معرفی‌شده بانک":"کارمند معرفی‌شده سازمان",isoDate(r[1])];
 case "brokerage-staff":return[validName(r[0])??"نام ثبت نشده",r[1]==="manager"?"مدیر":r[1]==="viewer"?"مشاهده":r[1]==="operations"?"عملیات":r[1]===""?"نقش ثبت نشده":null,r[2]==="active"?"فعال":r[2]==="inactive"?"غیرفعال":null];
 case "organization-plans":return [clean(r[0]),clean(r[1]),clean(r[2]),natural(r[3]),clean(r[4])];
 case "organization-evidence":return [clean(r[0]),masked(r[1]),amount(r[2]),isoDate(r[3]),isoDate(r[4]),r[5]==="PendingReconciliation"?"در انتظار تطبیق مالی":null];
 case "bank-plans":return [clean(r[0]),clean(r[1]),r[2]==="Public"?"عمومی":r[2]==="Organizational"?"سازمانی":null,status(r[3],planLabels),natural(r[4]),clean(r[5]),natural(r[6])];
 case "bank-requests":return [clean(r[0]),clean(r[1]),isoDate(r[2]),status(r[3],applicationLabels)];
 case "bank-funding":return [masked(r[0]),amount(r[1]),isoDate(r[2]),isoDate(r[3]),r[4]==="PendingReconciliation"?"در انتظار تطبیق مالی":null];
 case "brokerage-agreements":return [masked(r[0]),/^\d{1,3}(?:\.\d{1,4})?$/.test(r[1])&&Number(r[1])<=100?r[1]+"٪":null,day(r[2]),r[3]?day(r[3]):"بدون تاریخ پایان"];
 case "brokerage-evidence":return [r[0]==="receive"?"دریافت":r[0]==="pay"?"پرداخت":null,clean(r[1]),clean(r[2]),masked(r[3]),amount(r[4]),isoDate(r[5]),r[6]==="PendingReconciliation"?"در انتظار تطبیق مالی":null];
 case "admin-payments":return [maskedGuid(r[0]),maskedGuid(r[1]),formatPaymentKind(r[2]),natural(r[3]),amount(r[4]),formatPaymentStatus(r[5]),formatPaymentStatus(r[6]),isoDate(r[7]),isoDate(r[8])];
 case "admin-cases":return [maskedGuid(r[0]),r[1]?maskedGuid(r[1]):"—",formatCaseStatus(r[2]),formatCaseStatus(r[3]),formatCaseStatus(r[4]),formatCaseStatus(r[5]),formatCaseStatus(r[6]),formatCaseStatus(r[7]),formatCaseOperation(r[8]),isoDate(r[9])];
 case "admin-revenue":return [status(r[0],sources),maskedGuid(r[1]),r[2]==="RevenueReceiptReversal"?"برگشت درآمد":"درآمد ثبت‌شده",amount(r[3]),isoDate(r[4]),r[5]==="reversed"?"برگشت درآمد":r[5]==="recorded"?"ثبت‌شده":null];
 case "admin-settlement-normal":case "admin-settlement-cancellation":return [maskedGuid(r[0]),r[1]?amount(r[1]):"ثبت نشده",r[2]?status(r[2],settlementStatus)??"وضعیت نامشخص":"مدرک بازگشت ثبت نشده",journal(r[3]),r[4]?amount(r[4]):"ثبت نشده",r[5]?status(r[5],settlementStatus)??"وضعیت نامشخص":"ثبت نشده",journal(r[6]),isoDate(r[7])];
 case "admin-users":{
  const issuer=[validName(r[0]),validName(r[1])].filter(Boolean).join(" ");
  const name=issuer||validName(r[2])||"نام ثبت نشده";
  const created=!r[6]?"—":/^\d{1,15}$/.test(r[6])&&Number.isFinite(new Date(Number(r[6])).getTime())?faDate(new Date(Number(r[6])).toISOString()):null;
  return [name,r[3].startsWith("••••")&&r[3].length<=8?clean(r[3]):null,role(r[4]),r[5]==="active"?"فعال":r[5]==="inactive"?"غیرفعال":null,created];
 }
 }
}
export function parseScopedReport(raw:unknown,kind:ScopedReportKind,scopeId:string):CustomerReport|null{
 if(!object(raw)||raw.scopeId!==scopeId||raw.report!==kind||!Array.isArray(raw.rows)||raw.rows.length>cap(kind)||Object.keys(raw).some(k=>!["scopeId","report","rows"].includes(k)))return null;
 const rows:string[][]=[];
 for(const rawRow of raw.rows){
  if(!Array.isArray(rawRow)||rawRow.length!==inputWidths[kind]||!rawRow.every(x=>typeof x==="string"&&x.length<=4000))return null;
  const row=map(kind,rawRow as string[]);
  if(row.length!==defs[kind].headers.length||row.some(x=>x===null))return null;
  rows.push(row as string[]);
 }
 return {kind:kind.startsWith("admin-")?"admin":"partner",title:defs[kind].title,scope:
   kind==="brokerage-resources"?"گردش تأییدشده منابع؛ نه مانده واقعی حساب بانکی":
   kind==="brokerage-monthly-profits"?"عملکرد واقعی گزارش‌شده جدا از سود پرداخت‌شده و تأییدشده":
   kind==="brokerage-agreements"?"درصدهای توافق‌شده؛ نه سود قطعی یا مبالغ پرداخت‌شده":
   kind==="bank-funding"||kind==="brokerage-evidence"||kind==="organization-evidence"?"مستندات مجاز؛ ثبت مستند به معنی تأیید پرداخت نیست":
   "تمام نتایج مجاز فیلتر انتخاب‌شده در زمان تهیه گزارش",headers:defs[kind].headers,rows};
}
export function reportError(status:number):Response{
 const body=status===409?"تعداد نتایج از ظرفیت یک گزارش بیشتر است؛ خروجی ناقص ایجاد نشد. در صورت وجود فیلتر، بازه یا جست‌وجو را محدود کنید.":"گزارش در دسترس نیست یا دسترسی آن تأیید نشد.";
 return new Response(body,{status,headers:{"Content-Type":"text/plain; charset=utf-8","Cache-Control":"private, no-store","X-Content-Type-Options":"nosniff"}});
}
export function reportDownload(raw:unknown,kind:ScopedReportKind,scopeId:string):Response{
 const report=parseScopedReport(raw,kind,scopeId);if(!report)return reportError(502);
 return new Response(createCustomerReportXlsx(report,faDate(new Date().toISOString())),{headers:{
  "Content-Type":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
  "Content-Disposition":'attachment; filename="'+kind+'.xlsx"',
  "Cache-Control":"private, no-store","X-Content-Type-Options":"nosniff"
 }});
}
export type ReportFetchContext={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
export async function fetchScopedReport(context:ReportFetchContext,kind:ScopedReportKind,id:string,fetcher:typeof fetch=fetch):Promise<Response>{
 const paths:Partial<Record<ScopedReportKind,string>>={"brokerage-resources":"brokerages/ID/resources/export","brokerage-monthly-profits":"brokerages/ID/monthly-profits/export","bank-staff":"partners/banks/ID/staff-nominations/export","organization-staff":"partners/organizations/ID/staff-nominations/export","brokerage-staff":"brokerages/ID/staff/export","organization-plans":"partners/organizations/ID/overview/export","organization-evidence":"partners/organizations/ID/payment-evidence/export","bank-plans":"partners/banks/ID/read-summary/export","bank-requests":"partners/banks/ID/request-references/export","bank-funding":"partners/banks/ID/funding-evidence/export","brokerage-agreements":"brokerages/ID/agreements/export","brokerage-evidence":"brokerages/ID/documentary-evidence/export"};
 const path=paths[kind];if(!path||!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization)||!/^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i.test(id)||id==="00000000-0000-0000-0000-000000000000")return reportError(404);
 try{
  const origin=new URL(context.base);
  if(origin.username||origin.password||origin.pathname!=="/"||origin.search||origin.hash||!(origin.protocol==="https:"||context.allowPrivateApi&&origin.origin==="http://api:8080"||context.allowLocalHttp&&origin.protocol==="http:"&&["localhost","127.0.0.1"].includes(origin.hostname)))return reportError(404);
  const response=await fetcher(new URL("/api/v1/"+path.replace("ID",id.toLowerCase()),origin),{method:"GET",headers:{authorization:context.authorization,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(30000)});
  if(!response.ok)return reportError(response.status===409?409:404);
  const s=await response.text();if(s.length>20_000_000)return reportError(502);
  return reportDownload(JSON.parse(s),kind,id.toLowerCase());
 }catch{return reportError(502);}
}
