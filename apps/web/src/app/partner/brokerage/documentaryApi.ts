import "server-only";
import { headers } from "next/headers";
import { brokerageAuthorization,brokerageApiOrigin } from "@/lib/brokerageWebTransport";
import { documentaryId,parseDocumentaryPage } from "@/lib/brokerageDocumentaryData";

export async function documentaryRequest(id:string,page:number,submission?:{id:string;grantId:string;bankReference:string;amountRial:string;paidAtLocal:string;method:string;reason:string;receiptBase64:string}) {
 if(process.env.CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED!=="true"||process.env.CHARKHOONE_BROKERAGE_DOCUMENTARY_WEB_ENABLED!=="true"||!documentaryId(id)||page<1||page>10000||!Number.isInteger(page))return null;
 const h=await headers(),ingress=process.env.CHARKHOONE_BROKERAGE_WEB_INGRESS_ENABLED==="true",development=process.env.NODE_ENV==="development";
 const auth=brokerageAuthorization(ingress,development,h.get("authorization"),h.get("x-forwarded-access-token"));
 const origin=brokerageApiOrigin(process.env.CHARKHOONE_API_BASE_URL,ingress,development);
 if(!auth||!origin)return null;
 if(submission&&(!ingress||!process.env.CHARKHOONE_BROKERAGE_DOCUMENTARY_ORIGIN||h.get("origin")!==process.env.CHARKHOONE_BROKERAGE_DOCUMENTARY_ORIGIN))return null;
 try{
  const path="/api/v1/brokerages/"+id.toLowerCase()+"/documentary-evidence";
  const response=await fetch(new URL(submission?path:path+"?page="+page,origin),{
   method:submission?"POST":"GET",headers:{authorization:auth,accept:"application/json",...(submission?{"content-type":"application/json"}:{})},body:submission?JSON.stringify(submission):undefined,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(15000)
  });
  if(!response.ok)return null;
  const raw=await response.text();if(raw.length>150000)return null;
  const body:unknown=JSON.parse(raw);
  if(submission){
   const b=body as {id?:unknown;status?:unknown}|null;
   return b?.id===submission.id&&b.status==="PendingReconciliation"?{recorded:true as const}:null;
  }
  return parseDocumentaryPage(body,id.toLowerCase(),page);
 }catch{return null;}
}
