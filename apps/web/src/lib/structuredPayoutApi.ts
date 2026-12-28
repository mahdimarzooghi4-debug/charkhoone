import "server-only";
import {getPilotCase,isAdminPreviewMode,pilotApiRequest} from "@/lib/pilotOperations";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {structuredCollectionId} from "@/lib/structuredCollectionData";
import {parsePayoutSchedule,structuredPayoutPath,type PayoutPurpose} from "@/lib/structuredPayoutData";
export function structuredPayoutWebEnabled(){return !isAdminPreviewMode()&&process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED==="true";}
export function structuredPayoutOrigin(){
 const configured=process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ORIGIN;
 try{const u=new URL(configured??"");return u.protocol==="https:"&&u.origin===configured?u.origin:null;}catch{return null;}
}
async function allowed(){return structuredPayoutWebEnabled()&&(await readAdminPanelAccess()).mode==="admin";}
export async function readStructuredPayouts(contractId:string){
 const path=structuredPayoutPath(contractId,null,null);if(!path||!await allowed())return null;
 try{return parsePayoutSchedule(await pilotApiRequest<unknown>(path),contractId);}catch{return null;}
}
export async function requestStructuredPayout(caseId:string,contractId:string,month:number,purpose:PayoutPurpose){
 if(!structuredCollectionId(caseId)||!await allowed())return "not_available";
 const path=structuredPayoutPath(contractId,month,purpose);if(!path)return "not_available";
 try{
  const c=await getPilotCase(caseId);
  if(!structuredCollectionId(c.creditApplicationId)||c.creditApplicationId.toLowerCase()!==caseId.toLowerCase()||
   !structuredCollectionId(c.contractId)||c.contractId.toLowerCase()!==contractId.toLowerCase())return "not_available";
 }catch{return "not_available";}
 const find=async()=>(await readStructuredPayouts(contractId))?.items.find(i=>i.contractMonthNumber===month&&i.purpose===purpose);
 const item=await find();if(!item)return "not_available";
 if(item.requestId)return "recorded";
 if(!item.canRequest)return "not_available";
 try{
  const response=await pilotApiRequest<unknown>(path,{method:"POST"});
  if(!response||typeof response!=="object"||!("id" in response)||!structuredCollectionId(response.id))return "unconfirmed";
  return (await find())?.requestId===response.id.toLowerCase()?"recorded":"unconfirmed";
 }catch{return "unconfirmed";}
}
