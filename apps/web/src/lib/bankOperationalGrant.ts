import { isUuid, peopleWebEnabled, currentManager } from "@/lib/adminPartnerPeople";
import { readPartner } from "@/lib/adminPartnerDirectory";
import { pilotApiRequest, PilotApiError } from "@/lib/pilotOperations";

import { isBankOperationalCapability, sameId, parseOperationalGrant, type BankOperationalCapability, type BankOperationalGrant } from "@/lib/bankOperationalGrantData";
export {isBankOperationalCapability};
export type {BankOperationalCapability,BankOperationalGrant};

export function bankOperationalGrantEnabled(capability: BankOperationalCapability) {
  return peopleWebEnabled() && (capability === "manual-review"
    ? process.env.CHARKHOONE_ADMIN_BANK_MANUAL_REVIEW_GRANTS_ENABLED === "true"
    : process.env.CHARKHOONE_ADMIN_BANK_FUNDING_EVIDENCE_GRANTS_ENABLED === "true");
}
function path(partner:string,nomination:string,capability:BankOperationalCapability) {
  if(!isBankOperationalCapability(capability)||!bankOperationalGrantEnabled(capability)||!isUuid(partner)||!isUuid(nomination)) throw new Error("Unavailable");
  return `/api/v1/admin/banks/${partner}/manager-nominations/${nomination}/${capability}-grant`;
}
export async function readBankOperationalGrant(partner:string,nomination:string,user:string,bankId:string,capability:BankOperationalCapability) {
  if(!isUuid(user)||typeof bankId!=="string"||!bankId.trim()) throw new Error("Invalid scope");
  const result=await pilotApiRequest<unknown>(path(partner,nomination,capability));
  const parsed=parseOperationalGrant(result,nomination,user,bankId);
  if(!parsed) throw new Error("Invalid readback");
  return parsed;
}
export async function mutateBankOperationalGrant(partner:string,nomination:string,capability:BankOperationalCapability,revoke:boolean) {
  const grantPath=path(partner,nomination,capability);
  const [bank,manager]=await Promise.all([readPartner("banks",partner),currentManager("banks",partner)]);
  if(!sameId(bank.id,partner)||typeof bank.bankId!=="string"||!bank.bankId.trim()||
     !sameId(manager.partnerId,partner)||!sameId(manager.id,nomination)||!isUuid(manager.userId)||manager.cancelledAtUtc!==null) throw new Error("Invalid current nomination");
  let grant:BankOperationalGrant|undefined;
  try { grant=await readBankOperationalGrant(partner,nomination,manager.userId,bank.bankId,capability); }
  catch(e) { if(!(e instanceof PilotApiError&&e.status===404)) throw e; }
  if(revoke ? !grant||grant.revokedAtUtc!==null : grant?.revokedAtUtc!=null) throw new Error("Invalid grant state");
  await pilotApiRequest<void>(grantPath+(revoke?"/revoke":""),{method:revoke?"POST":"PUT"});
  const [freshBank,freshManager]=await Promise.all([readPartner("banks",partner),currentManager("banks",partner)]);
  if(!sameId(freshBank.id,partner)||typeof freshBank.bankId!=="string"||freshBank.bankId!==bank.bankId||!sameId(freshManager.partnerId,partner)||!sameId(freshManager.id,nomination)||!sameId(freshManager.userId,manager.userId)||freshManager.cancelledAtUtc!==null)throw new Error("Unconfirmed current nomination");
  const after=await readBankOperationalGrant(partner,nomination,freshManager.userId,freshBank.bankId,capability);
  if((revoke&&after.revokedAtUtc===null)||(!revoke&&after.revokedAtUtc!==null))throw new Error("Unconfirmed grant state");
}
