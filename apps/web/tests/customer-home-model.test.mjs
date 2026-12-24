import { test } from "node:test";
import assert from "node:assert/strict";
import { customerHomeSummary } from "../src/lib/customerHomeModel.ts";
import { parseCustomerProperties } from "../src/lib/customerPropertyData.ts";
const tenant="11111111-1111-4111-8111-111111111111",owner="22222222-2222-4222-8222-222222222222";
test("home counts only authoritative role-separated recent records; unavailable is not zero",()=>{
 const dashboard={contracts:[{contractId:tenant,status:"Active",role:"Tenant"},{contractId:owner,status:"Draft",role:"Owner"}],payments:[]};
 const empty=customerHomeSummary(dashboard,null,null,null);
 assert.equal(empty.activeContracts,1);assert.equal(empty.tenantPending,null);assert.equal(empty.activeMemberships,null);
 const financial={items:[{role:"Tenant",kind:"BankInterest",status:"Pending",requiresReconciliation:false},
 {role:"Owner",kind:"OwnerPayment",status:"Succeeded",requiresReconciliation:true},
 {role:"Tenant",kind:"BankInterest",status:"Succeeded",requiresReconciliation:false},
 {role:"Tenant",kind:"OwnerPayment",status:"Pending",requiresReconciliation:false}]};
 const result=customerHomeSummary(dashboard,financial,{items:[]},{status:"NeedsDocuments"});
 assert.equal(result.tenantPending.length,1);assert.equal(result.ownerPending.length,1);
 assert.equal(result.activeMemberships.length,0);assert(result.openApplication);
});
test("property page is bounded, distinct and fail closed",()=>{
 const sample={propertyId:tenant,contractId:owner,role:"Owner",status:"Active",updatedAtUtc:"2026-12-24T00:00:00Z"};
 const data={page:1,pageSize:20,hasMore:false,items:[sample]};
 assert.deepEqual(parseCustomerProperties(data,1),data);
 assert.equal(parseCustomerProperties({...data,items:[sample,sample]},1),null);
 assert.equal(parseCustomerProperties({...data,items:[{...sample,role:"Admin"}]},1),null);
 assert.equal(parseCustomerProperties({...data,items:[{...sample,propertyId:"bad"}]},1),null);
});
