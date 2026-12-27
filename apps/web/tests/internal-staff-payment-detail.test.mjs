import test from "node:test";
import assert from "node:assert/strict";
import {parseAdminPanelAccess,mayEnterAdminRoute,staffPanelPaths} from "../src/lib/adminRoutePolicy.ts";
import {parseStaffPaymentDetail} from "../src/lib/staffPaymentDetail.ts";
const id="11111111-1111-4111-8111-111111111111",path="/admin/payments/"+id;
const directory={canReadBanks:false,canReadOrganizations:false,canReadBrokerages:false};
const operations={canReadCaseQueue:false,canReadPaymentQueue:false,canReadUserDirectory:false,canCreateUser:false,canReadCaseDetail:false};
const context=o=>parseAdminPanelAccess({mode:"staff",permissions:directory,operations:{...operations,...o}});
test("payment detail is exact independent explicit read only, denied on revoke or old context",()=>{
 const a=context({canReadPaymentDetail:true});
 assert.equal(a.mode,"staff");assert.deepEqual(staffPanelPaths(a),["/admin"]);
 assert.equal(mayEnterAdminRoute(a,path,"GET"),true);assert.equal(mayEnterAdminRoute(a,path,"HEAD"),true);
 for(const p of ["/admin/payments","/admin/payments/reconciliation","/admin/payments/settlements","/admin/payments/manual","/admin/reports/admin-payments",path+"/extra",path+"/",path.replace("/payments/","/cases/")])
   assert.equal(mayEnterAdminRoute(a,p,"GET"),false,p);
 for(const method of ["POST","PUT","PATCH","DELETE"])assert.equal(mayEnterAdminRoute(a,path,method),false);
 assert.equal(mayEnterAdminRoute(context({canReadPaymentQueue:true}),path,"GET"),false);
 assert.equal(mayEnterAdminRoute(context({canReadPaymentDetail:false}),path,"GET"),false);
 assert.equal(mayEnterAdminRoute(context({canReadPaymentDetail:"true"}),path,"GET"),false);
});
test("payment detail payload is exact masked evidence with no unexpected identifiers or raw values",()=>{
 const data={paymentInstructionId:id,kind:"OwnerPayment",amountRial:"1234567890123456.78",paymentStatus:"ReconciliationRequired",contractMonthNumber:3,
   externalTransactionStatus:"Unknown",hasRecordedBeneficiary:true,hasExternalTransaction:true,hasExternalReference:true,hasReason:true,
   dueAtUtc:"2026-12-27T00:00:00Z",updatedAtUtc:"2026-12-26T00:00:00Z"};
 assert.deepEqual(parseStaffPaymentDetail(data,id),data);
 for(const bad of [{...data,paymentInstructionId:"22222222-2222-4222-8222-222222222222"},{...data,externalReference:"raw"},{...data,provider:"raw"},
  {...data,amountRial:123},{...data,amountRial:"1e5"},{...data,contractMonthNumber:0},{...data,hasExternalTransaction:false},{...data,hasReason:"true"},{...data,updatedAtUtc:"unknown"}])
   assert.equal(parseStaffPaymentDetail(bad,id),null);
});
