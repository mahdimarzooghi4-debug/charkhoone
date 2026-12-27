import {bankReadContext} from "../../../bankReadContext";
import {normalizeTomanToRial,reviewId,reviewRequest,manualReviewUiReady,validBankReference} from "@/lib/bankManualReview";
export async function POST(request:Request,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 if(!manualReviewUiReady()||kind!=="bank"||!reviewId(id)||process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED!=="true"||process.env.CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED!=="true")return new Response(null,{status:404});
 const origin=process.env.CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN;
 if(!origin||!/^https:\/\/[^/]+$/.test(origin)||request.headers.get("origin")!==origin)return new Response(null,{status:403});
 if(!request.headers.get("content-type")?.startsWith("application/x-www-form-urlencoded"))return new Response(null,{status:415});
 const raw=await request.text();if(raw.length>4096)return new Response(null,{status:413});
 const form=new URLSearchParams(raw);
 const allow=["approvalId","revision","decision","approvedLoanToman","decisionReference","confirmation"];
 if([...form.keys()].some(k=>!allow.includes(k)||form.getAll(k).length!==1))return new Response(null,{status:400});
 const approval=form.get("approvalId"),revision=form.get("revision"),decision=form.get("decision"),reference=form.get("decisionReference");
 if(!reviewId(approval)||!revision||!/^[a-f0-9]{64}$/.test(revision)||!validBankReference(reference)||
   reference!==reference.trim()||form.get("confirmation")!=="confirmed"||(decision!=="Approved"&&decision!=="Declined"))return new Response(null,{status:400});
 const amount=decision==="Approved"?normalizeTomanToRial(form.get("approvedLoanToman")??""):null;
 if((decision==="Approved"&&!amount)||(decision==="Declined"&&form.has("approvedLoanToman")))return new Response(null,{status:400});
 const response=await reviewRequest(await bankReadContext(),id,"/"+approval+"/decision","PUT",{revision,decision,approvedLoanRial:amount,decisionReference:reference,confirm:true});
 if(!response?.ok)return new Response(null,{status:409,headers:{"cache-control":"no-store"}});
 // Neutral redirect; successful decision state is rendered only from the
 // immutable API readback, never from a client-controlled query parameter.
 return new Response(null,{status:303,headers:{location:"/partner/bank/"+id+"/review?receipt="+approval,"cache-control":"no-store"}});
}
