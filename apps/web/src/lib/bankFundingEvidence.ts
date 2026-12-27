import "server-only";
import { headers } from "next/headers";
export const validId = (v:unknown):v is string => typeof v==="string" && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(v) && v!=="00000000-0000-0000-0000-000000000000";
const money=(v:unknown):v is string=>typeof v==="string"&&/^[1-9][0-9]{0,19}$/.test(v);
const date=(v:unknown):v is string=>typeof v==="string"&&Number.isFinite(Date.parse(v));
const object=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const label=(v:unknown,max:number):v is string=>typeof v==="string"&&v.trim().length>0&&v.length<=max;
export type Target={allocationId:string;freezeId:string;planTitle:string;planVersion:string;approvalReference:string;amountRial:string;requestedAtUtc:string};
export type Evidence={id:string;bankReference:string;amountRial:string;paidAtUtc:string;createdAtUtc:string;status:"PendingReconciliation"};
export type EvidencePage={bankName:string;targets:Target[];items:Evidence[];targetsHasMore:boolean;historyHasMore:boolean};
export const evidencePage=(v:unknown)=>typeof v==="string"&&/^[1-9][0-9]{0,3}$/.test(v)?Number(v):v==="10000"?10000:1;
async function call(partnerId:string,query:string,body?:string){
 if(!validId(partnerId)||process.env.CHARKHOONE_BANK_WEB_INGRESS_ENABLED!=="true"||process.env.CHARKHOONE_BANK_READ_WEB_ENABLED!=="true"||process.env.CHARKHOONE_BANK_FUNDING_EVIDENCE_WEB_ENABLED!=="true")return null;
 const token=(await headers()).get("x-forwarded-access-token");
 if(!token||!/^[A-Za-z0-9._-]+$/.test(token))return null;
 try{
  const base=new URL(process.env.CHARKHOONE_API_BASE_URL??"");
  if(base.username||base.password||base.pathname!=="/"||base.search||base.hash||
    (base.protocol!=="https:"&&base.origin!=="http://api:8080"))return null;
  return await fetch(new URL("/api/v1/partners/banks/"+partnerId+"/funding-evidence"+query,base),{
    method:body===undefined?"GET":"POST",headers:{authorization:"Bearer "+token,accept:"application/json",...(body===undefined?{}:{"content-type":"application/json","content-length":String(Buffer.byteLength(body))})},
    body,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(12000),
  });
 }catch{return null;}
}
export async function readFundingEvidence(partnerId:string,tp:number,hp:number):Promise<EvidencePage|null>{
 const res=await call(partnerId,"?targetPage="+tp+"&historyPage="+hp);
 if(!res?.ok)return null;
 try{
  const p:unknown=await res.json();
  if(!object(p)||p.partnerId!==partnerId||!label(p.bankName,256)||p.targetPage!==tp||p.historyPage!==hp||p.pageSize!==20||
    typeof p.targetsHasMore!=="boolean"||typeof p.historyHasMore!=="boolean"||!Array.isArray(p.targets)||!Array.isArray(p.items)||p.targets.length>20||p.items.length>20)return null;
  const targets:Target[]=[],items:Evidence[]=[];
  const allocationIds=new Set<string>(),freezeIds=new Set<string>(),receiptIds=new Set<string>(),bankReferences=new Set<string>();
  for(const t of p.targets){
   if(!object(t)||!validId(t.allocationId)||!validId(t.freezeId)||!label(t.planTitle,256)||!label(t.planVersion,64)||!label(t.approvalReference,256)||!money(t.amountRial)||!date(t.requestedAtUtc))return null;
   if(allocationIds.has(t.allocationId)||freezeIds.has(t.freezeId))return null;
   allocationIds.add(t.allocationId);freezeIds.add(t.freezeId);
   targets.push({allocationId:t.allocationId,freezeId:t.freezeId,planTitle:t.planTitle,planVersion:t.planVersion,approvalReference:t.approvalReference,amountRial:t.amountRial,requestedAtUtc:t.requestedAtUtc});
  }
  for(const i of p.items){
   if(!object(i)||!validId(i.id)||typeof i.bankReference!=="string"||!/^[A-Z0-9][A-Z0-9._/-]{0,119}$/.test(i.bankReference)||!money(i.amountRial)||!date(i.paidAtUtc)||!date(i.createdAtUtc)||i.status!=="PendingReconciliation")return null;
   if(receiptIds.has(i.id)||bankReferences.has(i.bankReference))return null;
   receiptIds.add(i.id);bankReferences.add(i.bankReference);
   items.push({id:i.id,bankReference:i.bankReference,amountRial:i.amountRial,paidAtUtc:i.paidAtUtc,createdAtUtc:i.createdAtUtc,status:i.status});
  }
  return {bankName:p.bankName,targets,items,targetsHasMore:p.targetsHasMore,historyHasMore:p.historyHasMore};
 }catch{return null;}
}
export async function submitFundingEvidence(partnerId:string,id:string,payload:Record<string,string>){
 const res=await call(partnerId,"",JSON.stringify(payload));
 if(!res?.ok)return false;
 try{const p=await res.json();return p.id===id&&p.status==="PendingReconciliation";}catch{return false;}
}

// Labels only: never substitute an account identifier or contact for a human
// name. Business bank tracking references are deliberately unaffected.
export function safeEvidenceName(value:unknown):string|null {
 if(typeof value!=="string")return null;
 const name=value.trim().replace(/\s+/g," ");
 const digits=name.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
 if(!name||name.length>120||!/[\p{L}]/u.test(name)||/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069@]/u.test(value)||
 /[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}/i.test(name)||/\d(?:[\s()+-]*\d){6,}/.test(digits))return null;
 return name;
}
export function evidenceManagerName(authorization:string|null):string|null {
 const match=authorization?.match(/^Bearer [A-Za-z0-9_-]+\.([A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+$/i);
 if(!match||match[1].length>32768)return null;
 try{
  const c:unknown=JSON.parse(Buffer.from(match[1],"base64url").toString("utf8"));
  if(!object(c))return null;
  const first=safeEvidenceName(c.given_name),last=safeEvidenceName(c.family_name);
  return first&&last?safeEvidenceName(first+" "+last):safeEvidenceName(c.name);
 }catch{return null;}
}
