const id=(v:unknown):v is string=>typeof v==="string"&&/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/iu.test(v)&&v!=="00000000-0000-0000-0000-000000000000";
const same=(v:unknown,expected:string)=>id(v)&&id(expected)&&v.toLowerCase()===expected.toLowerCase();
export type BoundContribution={allocationId:string;contractId:string;brokerageId:string;amountRial:string;requestId:string|null;state:"ReadyToRequest"|"PaymentRequested"|"PaymentConfirmed"};
export function parseBoundContribution(raw:unknown,contractId?:string,allocationId?:string):BoundContribution|null{
 if(!raw||typeof raw!=="object"||Array.isArray(raw))return null;
 const v=raw as Record<string,unknown>;
 if(Object.keys(v).some(k=>!["allocationId","contractId","brokerageId","amountRial","requestId","state"].includes(k))||
 !id(v.allocationId)||!id(v.contractId)||!id(v.brokerageId)||(contractId!==undefined&&!same(v.contractId,contractId))||
 (allocationId!==undefined&&!same(v.allocationId,allocationId))||typeof v.amountRial!=="string"||!/^[1-9][0-9]{0,27}$/.test(v.amountRial)||
 !(v.state==="ReadyToRequest"||v.state==="PaymentRequested"||v.state==="PaymentConfirmed")||
 !(v.state==="ReadyToRequest"?v.requestId===null:id(v.requestId)))return null;
 return {allocationId:v.allocationId.toLowerCase(),contractId:v.contractId.toLowerCase(),brokerageId:v.brokerageId.toLowerCase(),amountRial:v.amountRial,requestId:typeof v.requestId==="string"?v.requestId.toLowerCase():null,state:v.state};
}
export function parseBoundContributionForm(form:FormData,tenant:boolean){
 const keys=tenant?["applicationId","contractId","allocationId","confirm"]:["contractId","allocationId","confirm"];
 if(keys.some(k=>form.getAll(k).length!==1)||[...form.keys()].some(k=>!keys.includes(k))||form.get("confirm")!=="yes")return null;
 const applicationId=form.get("applicationId"),contractId=form.get("contractId"),allocationId=form.get("allocationId");
 if(!id(contractId)||!id(allocationId)||(tenant&&!id(applicationId)))return null;
 return {applicationId:id(applicationId)?applicationId.toLowerCase():null,contractId:contractId.toLowerCase(),allocationId:allocationId.toLowerCase()};
}
export function adminBoundContributionAllowed(target:URL,init:RequestInit){
 const match=/^\/api\/v1\/admin\/funding-allocations\/([0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})\/initial-brokerage-placement$/.exec(target.pathname);
 return process.env.CHARKHOONE_BOUND_CONTRIBUTION_WEB_ENABLED==="true"&&!!match&&id(match[1])&&!target.search&&!target.hash&&init.body==null&&["GET","POST"].includes((init.method??"GET").toUpperCase());
}
export function boundContributionStatus(state:BoundContribution["state"]){
 return state==="PaymentConfirmed"?"پرداخت تأییدشده":state==="PaymentRequested"?"درخواست ثبت‌شده؛ در انتظار پرداخت":"آماده ثبت درخواست پرداخت";
}
export const matchingBoundContribution=(before:BoundContribution,after:BoundContribution)=>before.allocationId===after.allocationId&&before.contractId===after.contractId&&before.brokerageId===after.brokerageId&&before.amountRial===after.amountRial&&after.requestId!==null&&after.state!=="ReadyToRequest";
export type BoundMembershipReadiness={applicationId:string;allocationId:string;approvedLoanRial:string;tenantContributionRial:string};
export function parseBoundMembershipReadiness(raw:unknown,applicationId:string):BoundMembershipReadiness|null{
 if(!raw||typeof raw!=="object"||Array.isArray(raw))return null;
 const v=raw as Record<string,unknown>,positive=(x:unknown):x is string=>typeof x==="string"&&/^[1-9][0-9]{0,27}$/.test(x);
 if(Object.keys(v).some(k=>!["applicationId","allocationId","approvedLoanRial","tenantContributionRial"].includes(k))||!same(v.applicationId,applicationId)||!id(v.allocationId)||!positive(v.approvedLoanRial)||!positive(v.tenantContributionRial))return null;
 return {applicationId:applicationId.toLowerCase(),allocationId:v.allocationId.toLowerCase(),approvedLoanRial:v.approvedLoanRial,tenantContributionRial:v.tenantContributionRial};
}
