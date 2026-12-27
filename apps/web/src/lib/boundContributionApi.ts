import "server-only";
import {customerApi,readCustomerDashboard} from "@/lib/customerPanelApi";
import {getPilotCase,pilotApiRequest,isAdminPreviewMode} from "@/lib/pilotOperations";
import {readAdminPanelAccess} from "@/lib/adminPanelAccess";
import {structuredCollectionId as id} from "@/lib/structuredCollectionData";
import {parseBoundMembershipReadiness,parseBoundContribution,matchingBoundContribution,type BoundContribution} from "@/lib/boundContributionData";
export function boundContributionWebEnabled(){return process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED==="true";}
export function boundContributionOrigin(){
 const configured=process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ORIGIN;
 try{const u=new URL(configured??"");return u.protocol==="https:"&&u.origin===configured?u.origin:null;}catch{return null;}
}
export const tenantBoundContributionEnabled=()=>boundContributionWebEnabled()&&process.env.CHARKHOONE_CUSTOMER_WEB_OTP_ENABLED==="true";
export const adminBoundContributionEnabled=()=>boundContributionWebEnabled()&&!isAdminPreviewMode();
const same=(a:unknown,b:string)=>id(a)&&id(b)&&a.toLowerCase()===b.toLowerCase();
const tenantPath=(applicationId:string)=>`/api/v1/credit-applications/${applicationId.toLowerCase()}/tenant-contribution-payment-request` as const;
const adminPath=(allocationId:string)=>`/api/v1/admin/funding-allocations/${allocationId.toLowerCase()}/initial-brokerage-placement`;
async function tenantResponse(applicationId:string,method:"GET"|"POST",contractId?:string,allocationId?:string){
 if(!tenantBoundContributionEnabled()||!id(applicationId))return null;
 try{const response=await customerApi(tenantPath(applicationId),method);return response?.ok?parseBoundContribution(await response.json(),contractId,allocationId):null;}catch{return null;}
}
export async function readTenantBoundContribution(applicationId:string,dashboard:Awaited<ReturnType<typeof readCustomerDashboard>>["dashboard"],contractId?:string){
 if(!dashboard)return null;
 const candidate=await tenantResponse(applicationId,"GET",contractId);
 return candidate&&dashboard.contracts.some(c=>c.role==="Tenant"&&same(c.contractId,candidate.contractId))?candidate:null;
}
async function adminAllowed(){return adminBoundContributionEnabled()&&(await readAdminPanelAccess()).mode==="admin";}
export async function readAdminBoundContribution(contractId:string,allocationId:string,method:"GET"|"POST"="GET"){
 if(!id(contractId)||!id(allocationId)||!await adminAllowed())return null;
 try{return parseBoundContribution(await pilotApiRequest<unknown>(adminPath(allocationId),{method}),contractId,allocationId);}catch{return null;}
}
type Outcome="recorded"|"not_available"|"unconfirmed";
async function request(before:BoundContribution|null,post:()=>Promise<BoundContribution|null>,get:()=>Promise<BoundContribution|null>):Promise<Outcome>{
 if(!before)return "not_available";
 if(before.requestId)return "recorded";
 if(before.state!=="ReadyToRequest")return "not_available";
 const submitted=await post();if(!submitted||!matchingBoundContribution(before,submitted))return "unconfirmed";
 const reread=await get();
 return reread&&matchingBoundContribution(before,reread)&&reread.requestId===submitted.requestId?"recorded":"unconfirmed";
}
export async function requestTenantBoundContribution(applicationId:string,contractId:string,allocationId:string){
 if(!tenantBoundContributionEnabled()||!id(applicationId)||!id(contractId)||!id(allocationId))return "not_available";
 const bootstrap=await readCustomerDashboard();
 const current=bootstrap.registration?.application;
 if(!current||!same(current.creditApplicationId,applicationId)||!bootstrap.dashboard?.contracts.some(c=>c.role==="Tenant"&&same(c.contractId,contractId)))return "not_available";
 const get=()=>tenantResponse(applicationId,"GET",contractId,allocationId);
 return request(await get(),()=>tenantResponse(applicationId,"POST",contractId,allocationId),get);
}
export async function requestAdminBoundContribution(caseId:string,contractId:string,allocationId:string){
 if(!await adminAllowed()||!id(caseId)||!id(contractId)||!id(allocationId))return "not_available";
 try{const item=await getPilotCase(caseId);
 if(!same(item.creditApplicationId,caseId)||!same(item.contractId,contractId)||!same(item.fundingAllocation?.id,allocationId)||!same(item.fundingAllocation?.contractId,contractId))return "not_available";
 }catch{return "not_available";}
 const get=()=>readAdminBoundContribution(contractId,allocationId);
 return request(await get(),()=>readAdminBoundContribution(contractId,allocationId,"POST"),get);
}

export async function readBoundMembershipReadiness(applicationId:string){
 if(!tenantBoundContributionEnabled()||!id(applicationId))return null;
 try{const response=await customerApi(`/api/v1/credit-applications/${applicationId.toLowerCase()}/bound-membership-readiness`);
 return response?.ok?parseBoundMembershipReadiness(await response.json(),applicationId):null;}catch{return null;}
}
