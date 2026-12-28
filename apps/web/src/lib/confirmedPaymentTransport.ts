import {confirmedPaymentPath,parseConfirmedPaymentPage,type ConfirmedPaymentScope} from "./confirmedPaymentData";
import {confirmedPaymentDownload,confirmedPaymentReportError} from "./confirmedPaymentWorkbook";
export type ConfirmedPaymentContext={enabled:boolean;authorization:string|null;base:string;allowLocalHttp:boolean;allowPrivateApi?:boolean};
function target(context:ConfirmedPaymentContext,scope:"bank"|"organization",scopeId:string,page:number|null):URL|null{
  const path=confirmedPaymentPath(scope,scopeId,page);
  if(!path||!context.enabled||!context.authorization||!/^Bearer [A-Za-z0-9._-]+$/.test(context.authorization)||context.authorization.length>16391)return null;
  try{
    const origin=new URL(context.base);
    if(origin.username||origin.password||origin.pathname!=="/"||origin.search||origin.hash||
      !(origin.protocol==="https:"||(context.allowPrivateApi&&origin.origin==="http://api:8080")||
        (context.allowLocalHttp&&origin.protocol==="http:"&&["localhost","127.0.0.1"].includes(origin.hostname))))return null;
    return new URL(path,origin);
  }catch{return null;}
}
async function request(context:ConfirmedPaymentContext,path:URL,ms:number,fetcher:typeof fetch){
  return fetcher(path,{method:"GET",headers:{authorization:context.authorization!,accept:"application/json"},cache:"no-store",redirect:"error",signal:AbortSignal.timeout(ms)});
}
export async function readConfirmedPayments(context:ConfirmedPaymentContext,scope:Exclude<ConfirmedPaymentScope,"admin">,scopeId:string,page:number,fetcher:typeof fetch=fetch){
  const path=target(context,scope,scopeId,page);if(!path)return null;
  try{
    const response=await request(context,path,8000,fetcher);
    if(!response.ok)return null;
    const raw=await response.text();if(raw.length>150000)return null;
    return parseConfirmedPaymentPage(JSON.parse(raw),scope,scopeId,page);
  }catch{return null;}
}
export async function exportConfirmedPayments(context:ConfirmedPaymentContext,scope:Exclude<ConfirmedPaymentScope,"admin">,scopeId:string,fetcher:typeof fetch=fetch){
  const path=target(context,scope,scopeId,null);if(!path)return confirmedPaymentReportError(404);
  try{
    const response=await request(context,path,30000,fetcher);
    if(!response.ok)return confirmedPaymentReportError(response.status===409?409:404);
    const raw=await response.text();if(raw.length>20_000_000)return confirmedPaymentReportError(502);
    return confirmedPaymentDownload(JSON.parse(raw),scope,scopeId);
  }catch{return confirmedPaymentReportError(502);}
}
