import {notFound} from "next/navigation";
import {bankReadContext} from "../../bankReadContext";
import {parseReviewPage,reviewId,reviewRequest} from "@/lib/bankManualReview";
export const dynamic="force-dynamic";
export default async function BankReviewPage({params,searchParams}:{params:Promise<{kind:string;id:string}>;searchParams:Promise<{page?:string;result?:string}>}){
 const {kind,id}=await params;const query=await searchParams;
 if(kind!=="bank"||!reviewId(id)||process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED!=="true"||process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED!=="true")notFound();
 const page=Number(query.page??"1");if(!Number.isSafeInteger(page)||page<1||page>10000)notFound();
 const context=await bankReadContext();
 const response=await reviewRequest(context,id,"?page="+page+"&pageSize=20","GET");
 if(!response?.ok)notFound();
 const data=parseReviewPage(await response.json().catch(()=>null),page);if(!data)notFound();
 const root="/partner/bank/"+id;
 const digits=new Intl.NumberFormat("fa-IR");
 return <main dir="rtl" className="space-y-5 p-6">
 <a href={root+"/summary"}>بازگشت به خانه ←</a><h1 className="text-xl font-bold">بررسی درخواست‌های بانک</h1>
 <p>تصمیم بانک فقط برای درخواست دارای رضایت معتبر و نسخه مشخص طرح ثبت می‌شود. ثبت تصمیم به معنی پرداخت یا تأمین مالی نیست.</p>
 {query.result==="recorded"&&<p role="status">تصمیم ثبت شد؛ پردازش تأمین مالی مستقل است.</p>}
 {query.result==="failed"&&<p role="alert">ثبت تصمیم ممکن نبود. اعتبار درخواست و مجوز را دوباره بررسی کنید.</p>}
 {!data.items.length&&<p>در این صفحه درخواستی برای بررسی در دسترس نیست.</p>}
 {data.items.map(item=><article key={item.approvalId} className="rounded-xl border bg-white p-5 space-y-3">
 <h2 className="font-bold">{item.planTitle}</h2><p>زمان ثبت: {new Date(item.createdAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran"})}</p>
 <p>رتبه اعتباری: <bdi>{item.grade.replace(/[0-9]/g,c=>"۰۱۲۳۴۵۶۷۸۹"[Number(c)])}</bdi></p>
 <p>حداکثر مبلغ واجد شرایط: {digits.format(BigInt(item.maximumEligibleLoanRial))} ریال</p>
 {item.decisionRecorded?<p>تصمیم ثبت شده؛ در انتظار بررسی سامانه</p>:<div className="grid gap-3 md:grid-cols-2">
 {(["Approved","Declined"] as const).map(decision=><form key={decision} method="post" action={root+"/review/decision"} className="rounded-lg border p-4 space-y-3">
 <h3>{decision==="Approved"?"تأیید درخواست":"رد درخواست"}</h3>
 <input type="hidden" name="approvalId" value={item.approvalId}/><input type="hidden" name="revision" value={item.revision}/>
 <input type="hidden" name="decision" value={decision}/>
 {decision==="Approved"&&<label className="block">مبلغ مصوب (ریال)<input required name="approvedLoanRial" inputMode="numeric" maxLength={16} className="block border rounded w-full"/></label>}
 <label className="block">شماره مرجع رسمی تصمیم بانک<input required name="decisionReference" maxLength={200} className="block border rounded w-full"/></label>
 <p>اطلاعات هویتی و شماره حساب را وارد نکنید.</p>
 <label><input required name="confirmation" value="confirmed" type="checkbox"/> مسئولیت صحت این تصمیم را تأیید می‌کنم.</label>
 <button type="submit" className="block rounded bg-[#0d3835] text-white px-4 py-2">ثبت {decision==="Approved"?"تأیید":"رد"}</button>
 </form>)}</div>}
 </article>)}
 <nav className="flex gap-4" aria-label="صفحات">{page>1&&<a href={root+"/review?page="+(page-1)}>صفحه قبل</a>}<span>صفحه {digits.format(page)}</span>{data.hasMore&&<a href={root+"/review?page="+(page+1)}>صفحه بعد ←</a>}</nav>
 </main>;
}
