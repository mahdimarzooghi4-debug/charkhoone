import test from "node:test";
import assert from "node:assert/strict";
import { isPartnerGrantRoute } from "../src/lib/partnerGrantRoutePolicy.ts";
import { parseOperationalGrant,isBankOperationalCapability,planGrantDiscoveryLink } from "../src/lib/bankOperationalGrantData.ts";
const partner="11111111-1111-4111-8111-111111111111", nomination="22222222-2222-4222-8222-222222222222", user="33333333-3333-4333-8333-333333333333", bank="example-bank";
const grant={nominationId:nomination,userId:user,bankId:bank,authorizedAtUtc:"2026-12-26T00:00:00Z",revokedAtUtc:null};
test("operational grant responses require exact scope and real timestamps",()=>{
 assert.deepEqual(parseOperationalGrant(grant,nomination,user,bank),grant);
 for(const mismatch of [{bankId:"other"},{nominationId:partner},{userId:partner},{authorizedAtUtc:"invalid"},{revokedAtUtc:"invalid"}])assert.equal(parseOperationalGrant({...grant,...mismatch},nomination,user,bank),null);
 assert.equal(parseOperationalGrant(grant,nomination,user,""),null);
 assert.equal(parseOperationalGrant({...grant,revokedAtUtc:"2026-12-27T00:00:00Z"},nomination,user,bank).revokedAtUtc,"2026-12-27T00:00:00Z");
});
test("only the two independent bank capability segments are admitted",()=>{
 for(const cap of ["manual-review","funding-evidence"]){
   assert.equal(isBankOperationalCapability(cap),true);
   const url=new URL(`https://test.invalid/api/v1/admin/banks/${partner}/manager-nominations/${nomination}/${cap}-grant`);
   assert.equal(isPartnerGrantRoute(url,{}),true);
   assert.equal(isPartnerGrantRoute(url,{method:"PUT"}),true);
   assert.equal(isPartnerGrantRoute(url,{method:"PUT",body:"{}"}),false);
   assert.equal(isPartnerGrantRoute(url,{method:"POST"}),false);
   assert.equal(isPartnerGrantRoute(new URL(url.href+"/revoke"),{method:"POST"}),true);
   for(const forbidden of [url.href.replace("/banks/","/organizations/"),url.href+"?other=true",url.href.replace(nomination,"00000000-0000-0000-0000-000000000000"),url.href+"/other"]) assert.equal(isPartnerGrantRoute(new URL(forbidden),{method:"PUT"}),false);
 }
 assert.equal(isBankOperationalCapability("all"),false);
});

test("combined grant transport retains plan authoring, review, evidence, and separate organization scope",()=>{
 for(const cap of ["plan-authoring","manual-review","funding-evidence","read-summary","request-reference"]){
  const url=new URL(`https://test.invalid/api/v1/admin/banks/${partner}/manager-nominations/${nomination}/${cap}-grant`);
  assert.equal(isPartnerGrantRoute(url,{method:"GET"}),true,cap);
  assert.equal(isPartnerGrantRoute(url,{method:"PUT"}),true,cap);
  assert.equal(isPartnerGrantRoute(new URL(url.href+"/revoke"),{method:"POST"}),true,cap);
  assert.equal(isPartnerGrantRoute(new URL(url.href.replace("/banks/","/organizations/")),{method:"PUT"}),false,cap);
 }
 const org=new URL(`https://test.invalid/api/v1/admin/organizations/${partner}/manager-nominations/${nomination}/organization-read-grant`);
 assert.equal(isPartnerGrantRoute(org,{method:"PUT"}),true);
 assert.equal(isPartnerGrantRoute(new URL(org.href.replace("/organizations/","/banks/")),{method:"PUT"}),false);
});

test("plan grant discovery requires feature flag and exact active selected bank manager readback",()=>{
 const b={id:partner,bankId:bank},m={id:nomination,partnerId:partner,userId:user,cancelledAtUtc:null};
 const link=(enabled=true,kind="banks",scope=partner,selected=b,manager=m,read=grant)=>planGrantDiscoveryLink(enabled,kind,scope,selected,manager,read);
 assert.equal(link(),"/admin/partners/bank-plan-authoring?partner="+partner);
 assert.equal(link(false),null);assert.equal(link(true,"organizations"),null);
 assert.equal(link(true,"banks",user),null);assert.equal(link(true,"banks",partner,{...b,id:user}),null);
 assert.equal(link(true,"banks",partner,b,{...m,partnerId:user}),null);
 assert.equal(link(true,"banks",partner,b,{...m,cancelledAtUtc:"2026-12-26"}),null);
 assert.equal(link(true,"banks",partner,b,m,{...grant,nominationId:user}),null);
});

import {bankDisplay,bankHumanName,bankIdentityName} from "../src/lib/bankDisplay.ts";
test("bank display keeps official descriptive digits Persian and strips identity tokens only from labels",()=>{
 assert.equal(bankDisplay("طرح "+partner+" 12"),"طرح  ۱۲");assert.equal(bankIdentityName("بانک 2"),"بانک ۲");
 for(const value of ["bank@example.test","بانک 09123456789","a".repeat(32),"a".repeat(64),"بانک\u202e"])assert.equal(bankIdentityName(value),"بانک");
 assert.equal(bankHumanName("مریم احمدی"),"مریم احمدی");assert.equal(bankHumanName("مریم 09123456789"),null);assert.equal(bankHumanName("a".repeat(32)),null);
});
