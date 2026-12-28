import {test} from "node:test";
import assert from "node:assert/strict";
import {parsePlatformRevenue,parsePlatformRevenueForm,adminPlatformRevenueAllowed,parsePlatformRevenuePaymentForm} from "../src/lib/brokeragePlatformRevenue.ts";
const scope="12345678-1234-4234-8234-123456789012",agreement="23456789-2345-4345-8345-234567890123",id="34567890-3456-4456-8456-345678901234";
test("separately declared amount converts Persian toman exactly; rejects foreign/duplicate fields",()=>{
 const form=new FormData();for(const [k,v] of Object.entries({id,agreementId:agreement,year:"۱۴۰۵",month:"۸",amountToman:"۱۰۰٬۰۰۰",confirm:"yes"}))form.append(k,v);
 assert.equal(parsePlatformRevenueForm(form).amountRial,"1000000");
 form.append("amountToman","1");assert.equal(parsePlatformRevenueForm(form),null);
});
test("platform revenue history is exact scope and never conflates a pending request with payment",()=>{
 const x={brokerageId:scope,persianYear:1405,persianMonth:9,hasMore:false,agreements:[{id:agreement,contractReference:"Fixture",ratePercent:"2"}],items:[{id,agreementId:agreement,contractReference:"Fixture",persianYear:1405,persianMonth:8,amountRial:"6",declaredByAdmin:true,paymentRequested:false,confirmedAtUtc:null}]};
 assert.equal(parsePlatformRevenue(x,scope).items[0].confirmedAtUtc,null);
 assert.equal(parsePlatformRevenue(x,agreement),null);
 assert.equal(parsePlatformRevenue({...x,items:[...x.items,...x.items]},scope),null);
});
test("admin scoped declaration permits exact GET and JSON POST only",()=>{
 process.env.CHARKHOONE_BROKERAGE_PLATFORM_REVENUE_WEB_ENABLED="true";
 const u=new URL("https://fixture.invalid/api/v1/admin/brokerages/"+scope+"/platform-revenue");
 assert.equal(adminPlatformRevenueAllowed(u,{}),true);
 assert.equal(adminPlatformRevenueAllowed(u,{method:"POST"}),false);assert.equal(adminPlatformRevenueAllowed(u,{method:"POST",body:"{}"}),true);
 u.search="?foreign=1";assert.equal(adminPlatformRevenueAllowed(u,{}),false);
 delete process.env.CHARKHOONE_BROKERAGE_PLATFORM_REVENUE_WEB_ENABLED;
});

test("manager can request only an existing declaration ID, never send an amount",()=>{const f=new FormData();f.append("declarationId",id);assert.equal(parsePlatformRevenuePaymentForm(f),id);f.append("amountToman","1");assert.equal(parsePlatformRevenuePaymentForm(f),null);});
