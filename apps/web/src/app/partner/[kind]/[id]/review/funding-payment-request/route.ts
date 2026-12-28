import {bankReadContext} from "../../../bankReadContext";
import {bankFundingPaymentCandidate,reviewId,manualReviewUiReady} from "@/lib/bankManualReview";
export async function POST(request:Request,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 if(!manualReviewUiReady()||kind!=="bank"||!reviewId(id))return new Response(null,{status:404});
 const origin=process.env.CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN;
 if(!origin||!/^https:\/\/[^/]+$/.test(origin)||request.headers.get("origin")!==origin)return new Response(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new Response(null,{status:415});
 const raw=await request.text();if(raw.length>1024)return new Response(null,{status:413});
 const form=new URLSearchParams(raw);
 if([...form.keys()].some(k=>!["approvalId","confirmation"].includes(k)||form.getAll(k).length!==1))return new Response(null,{status:400});
 const approval=form.get("approvalId");
 if(!reviewId(approval)||form.get("confirmation")!=="confirmed")return new Response(null,{status:400});
 const result=await bankFundingPaymentCandidate(await bankReadContext(),id,approval,true);
 if(!result||result.state!=="PaymentRequested")return new Response(null,{status:409,headers:{"cache-control":"no-store"}});
 return new Response(null,{status:303,headers:{location:"/partner/bank/"+id+"/review?receipt="+approval,"cache-control":"no-store"}});
}
