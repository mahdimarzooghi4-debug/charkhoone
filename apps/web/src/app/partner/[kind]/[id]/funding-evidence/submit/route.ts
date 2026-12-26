import { NextResponse } from "next/server";
import { validId, submitFundingEvidence } from "@/lib/bankFundingEvidence";
const ascii=(value:string)=>value.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
export async function POST(request:Request,{params}:{params:Promise<{kind:string;id:string}>}){
 const {kind,id}=await params;
 if(kind!=="bank"||!validId(id))return new NextResponse(null,{status:404});
 const origin=process.env.CHARKHOONE_BANK_FUNDING_EVIDENCE_ORIGIN;
 try{if(!origin||new URL(origin).origin!==origin||new URL(origin).protocol!=="https:"||request.headers.get("origin")!==origin)return new NextResponse(null,{status:403});}
 catch{return new NextResponse(null,{status:403});}
 const back=(result:string,requestId?:string)=>NextResponse.redirect(origin+"/partner/bank/"+id+"/funding-evidence?result="+result+(requestId?"&retry="+requestId:""),303);
 if(!/^multipart\/form-data;/.test(request.headers.get("content-type")??"")||!/^\d+$/.test(request.headers.get("content-length")??"")||
  Number(request.headers.get("content-length"))>2_120_000)return back("invalid");
 let form:FormData;
 try{form=await request.formData();}catch{return back("invalid");}
 const names=["id","allocationId","freezeId","bankReference","amountRial","paidAtLocal","method","reason","receipt"];
 if([...form.keys()].some(k=>!names.includes(k))||names.some(k=>form.getAll(k).length!==1))return back("invalid");
 const field=(k:string)=>typeof form.get(k)==="string"?String(form.get(k)):"";
 const rid=field("id"), allocationId=field("allocationId"),freezeId=field("freezeId");
 if(!validId(rid)||!validId(allocationId)||!validId(freezeId))return back("invalid");
 const bankReference=ascii(field("bankReference")).trim().toUpperCase(),amountRial=ascii(field("amountRial")).trim();
 const method=field("method"),reason=field("reason").trim(),paidAtLocal=field("paidAtLocal");
 const file=form.get("receipt");
 if(!/^[A-Z0-9][A-Z0-9._/-]{0,119}$/.test(bankReference)||!/^[0-9]{1,20}$/.test(amountRial)||!["transfer","paya","satna"].includes(method)||
 !reason||reason.length>1000||!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(paidAtLocal)||!(file instanceof File)||file.size===0||file.size>2_097_152)return back("invalid",rid);
 const ok=await submitFundingEvidence(id,rid,{id:rid,allocationId,freezeId,bankReference,amountRial,method,reason,paidAtLocal,receiptBase64:Buffer.from(await file.arrayBuffer()).toString("base64")});
 return back(ok?"recorded":"unconfirmed",rid);
}
