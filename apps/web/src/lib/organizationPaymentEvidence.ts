type Context={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
const uuid=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const obj=(v:unknown):v is Record<string,unknown>=>!!v&&typeof v==="object"&&!Array.isArray(v);
const label=(v:unknown,max:number):v is string=>typeof v==="string"&&v.trim().length>0&&v.length<=max&&!/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/u.test(v);
const date=(v:unknown):v is string=>typeof v==="string"&&Number.isFinite(Date.parse(v));
export const organizationPaymentWebEnabled=()=>process.env.CHARKHOONE_ORGANIZATION_PAYMENT_EVIDENCE_WEB_ENABLED==="true";
export type EvidencePage={organizationId:string;page:number;bankPage:number;hasMore:boolean;banksHaveMore:boolean;banks:{id:string;name:string}[];items:{id:string;bankReference:string;issuerName:string;amountRial:string;paidAtUtc:string;createdAtUtc:string;status:"PendingReconciliation"}[]};
const validPage=(v:number)=>Number.isSafeInteger(v)&&v>=1&&v<=10000;
function baseContext(c:Context,id:string):URL|null{
 if(!organizationPaymentWebEnabled()||!c.enabled||!c.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(c.authorization)||!uuid(id))return null;
 try{const u=new URL(c.base);if(u.username||u.password||u.search||u.hash||u.pathname!=="/")return null;
 return u.protocol==="https:"||(c.allowPrivateApi&&u.origin==="http://api:8080")||(c.allowLocalHttp&&u.protocol==="http:"&&["localhost","127.0.0.1"].includes(u.hostname))?u:null;
 }catch{return null;}
}
export function parseOrganizationPaymentPage(v:unknown,id:string,page:number,bankPage:number):EvidencePage|null{
 if(!obj(v)||v.organizationId!==id||v.page!==page||v.bankPage!==bankPage||v.pageSize!==20||
 typeof v.hasMore!=="boolean"||typeof v.banksHaveMore!=="boolean"||!Array.isArray(v.banks)||!Array.isArray(v.items)||v.banks.length>20||v.items.length>20)return null;
 const banks:EvidencePage["banks"]=[],items:EvidencePage["items"]=[],bids=new Set<string>(),ids=new Set<string>();
 for(const b of v.banks){if(!obj(b)||!uuid(b.id)||bids.has(b.id)||!label(b.name,256))return null;bids.add(b.id);banks.push({id:b.id,name:b.name});}
 for(const i of v.items){if(!obj(i)||!uuid(i.id)||ids.has(i.id)||typeof i.bankReference!=="string"||!/^[A-Z0-9][A-Z0-9._/-]{0,119}$/.test(i.bankReference)||!label(i.issuerName,256)||
 typeof i.amountRial!=="string"||!/^[1-9][0-9]{0,19}$/.test(i.amountRial)||!date(i.paidAtUtc)||!date(i.createdAtUtc)||i.status!=="PendingReconciliation")return null;
 ids.add(i.id);items.push({id:i.id,bankReference:i.bankReference,issuerName:i.issuerName,amountRial:i.amountRial,paidAtUtc:i.paidAtUtc,createdAtUtc:i.createdAtUtc,status:i.status});
 }
 return {organizationId:id,page,bankPage,hasMore:v.hasMore,banksHaveMore:v.banksHaveMore,banks,items};
}
export async function readOrganizationPaymentEvidence(c:Context,id:string,page:number,bankPage=1,fetcher:typeof fetch=fetch):Promise<EvidencePage|null>{
 const base=baseContext(c,id);if(!base||!validPage(page)||!validPage(bankPage))return null;
 try{const res=await fetcher(new URL("/api/v1/partners/organizations/"+id+"/payment-evidence?page="+page+"&bankPage="+bankPage,base),{headers:{authorization:c.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(8000)});
 return res.ok?parseOrganizationPaymentPage(await res.json(),id,page,bankPage):null;}catch{return null;}
}
const digits=(s:string)=>s.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-0x6f0)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-0x660));
export function parseOrganizationPaymentForm(form:FormData){
 const keys=["id","issuerBankId","bankReference","amountRial","paidAtLocal","method","reason","receipt","confirm"];
 if([...form.keys()].some(k=>!keys.includes(k)||form.getAll(k).length!==1)||keys.some(k=>!form.has(k)))return null;
 const get=(k:string)=>{const v=form.get(k);return typeof v==="string"?v.trim():"";};
 const id=get("id"),issuerBankId=get("issuerBankId"),bankReference=digits(get("bankReference")).toUpperCase(),amountRial=digits(get("amountRial")),paidAtLocal=get("paidAtLocal"),method=get("method"),reason=get("reason");
 const receipt=form.get("receipt");
 if(!uuid(id)||!uuid(issuerBankId)||!/^([A-Z0-9][A-Z0-9._/-]{0,119})$/.test(bankReference)||!/^[1-9][0-9]{0,19}$/.test(amountRial)||
 !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(paidAtLocal)||!["transfer","paya","satna","cash"].includes(method)||!label(reason,900)||get("confirm")!=="true"||
 !(receipt instanceof File)||receipt.size<1||receipt.size>2*1024*1024)return null;
 return {id,issuerBankId,bankReference,amountRial,paidAtLocal,method,reason,receipt,confirm:true as const};
}
export async function submitOrganizationPaymentEvidence(c:Context,id:string,form:NonNullable<ReturnType<typeof parseOrganizationPaymentForm>>,fetcher:typeof fetch=fetch){
 const base=baseContext(c,id);if(!base)return false;
 try{const {receipt,...other}=form;const body=JSON.stringify({...other,receiptBase64:Buffer.from(await receipt.arrayBuffer()).toString("base64")});
 const res=await fetcher(new URL("/api/v1/partners/organizations/"+id+"/payment-evidence",base),{method:"POST",headers:{authorization:c.authorization!,accept:"application/json","content-type":"application/json","content-length":String(Buffer.byteLength(body))},body,cache:"no-store",redirect:"error",signal:AbortSignal.timeout(12000)});
 if(!res.ok)return false;const v:unknown=await res.json();return obj(v)&&v.id===form.id&&v.status==="PendingReconciliation";
 }catch{return false;}
}
