import test from "node:test";
import assert from "node:assert/strict";
import {parseBankPlanAuthoring,parseBankPlanForm,mutateBankPlan} from "../src/lib/bankPlanAuthoring.ts";
const partner="11111111-1111-4111-8111-111111111111",draft="22222222-2222-4222-8222-222222222222";
const relation="33333333-3333-4333-8333-333333333333",brokerage="44444444-4444-4444-8444-444444444444";
const second="55555555-5555-4555-8555-555555555555";
const context={enabled:true,authorization:"Bearer test-fixture",apiBaseUrl:"https://example.invalid/",allowLocalHttp:false};
test("plan editor consumes only exact eligible relationship and keeps legacy shape",()=>{
 const base={partnerId:partner,bankName:"بانک",page:1,termMonths:12,hasMoreDrafts:false,hasMoreSources:false,canPublish:true,
  drafts:[{id:draft,planId:draft,version:"v1",sourceVersionId:null,title:"طرح",interestTerms:"شرایط",createdAtUtc:"2026-12-27T00:00:00Z",publishedAtUtc:null,detailsJson:null,brokerageRelationshipId:relation}],
  publishedPlans:[],organizations:[],brokerageBindingEnabled:true,brokerages:[{relationshipId:relation,brokerageId:brokerage,name:"کارگزاری"}]};
 const result=parseBankPlanAuthoring(base,partner,1);
 assert.equal(result?.drafts[0].brokerageRelationshipId,relation);
 assert.deepEqual(result?.brokerages,base.brokerages);
 assert.equal(parseBankPlanAuthoring({...base,brokerages:[...base.brokerages,{relationshipId:second,brokerageId:brokerage,name:"Other"}]},partner,1),null);
 assert.equal(parseBankPlanAuthoring({...base,drafts:[{...base.drafts[0],brokerageRelationshipId:"name"}]},partner,1),null);
});
test("form uses exact approved relationship id, expected prior value and no injected fields",async()=>{
 const form=new FormData();
 for(const [k,v] of Object.entries({action:"edit",id:draft,title:"Plan",interestTerms:"Terms",expectedTitle:"Plan",expectedTerms:"Terms",brokerageRelationshipId:second,expectedBrokerageRelationshipId:relation}))form.set(k,v);
 const mutation=parseBankPlanForm(form);
 assert.deepEqual(mutation,{action:"edit",id:draft,title:"Plan",interestTerms:"Terms",expectedTitle:"Plan",expectedTerms:"Terms",brokerageRelationshipId:second,expectedBrokerageRelationshipId:relation});
 assert.equal(await mutateBankPlan(context,partner,mutation,async(url,init)=>{
  assert.equal(url.pathname,"/api/v1/partners/banks/"+partner+"/plan-authoring/draft/"+draft);
  assert.equal(init.method,"PUT");assert.deepEqual(JSON.parse(init.body),{title:"Plan",interestTerms:"Terms",expectedTitle:"Plan",expectedTerms:"Terms",brokerageRelationshipId:second,expectedBrokerageRelationshipId:relation});return new Response(null,{status:204});
 }),true);
 form.append("brokerageRelationshipId",relation);assert.equal(parseBankPlanForm(form),null);
 form.delete("brokerageRelationshipId");form.set("brokerageRelationshipId","");form.delete("expectedBrokerageRelationshipId");assert.equal(parseBankPlanForm(form),null);
});

import {isPartnerGrantRoute} from "../src/lib/partnerGrantRoutePolicy.ts";
test("admin relationship transport is exact method/body, never broad partner routes",()=>{
 const list=new URL("https://example.invalid/api/v1/admin/banks/"+partner+"/brokerage-relationships");
 const item=new URL(list.href+"/"+relation);
 assert.equal(isPartnerGrantRoute(list,{}),true);
 assert.equal(isPartnerGrantRoute(item,{method:"PUT",headers:{"content-type":"application/json"},body:JSON.stringify({brokerageId:brokerage})}),true);
 assert.equal(isPartnerGrantRoute(new URL(item.href+"/revoke"),{method:"POST"}),true);
 for(const body of ["{}",JSON.stringify({brokerageId:brokerage,all:true}),JSON.stringify({brokerageId:"name"}),JSON.stringify({brokerageId:"00000000-0000-0000-0000-000000000000"})]){
  assert.equal(isPartnerGrantRoute(item,{method:"PUT",headers:{"content-type":"application/json"},body}),false);
 }
 assert.equal(isPartnerGrantRoute(item,{method:"GET"}),false);
 assert.equal(isPartnerGrantRoute(new URL(item.href+"?other=true"),{method:"PUT",headers:{"content-type":"application/json"},body:JSON.stringify({brokerageId:brokerage})}),false);
 assert.equal(isPartnerGrantRoute(new URL(list.href.replace("/banks/","/organizations/")),{}),false);
});
test("bank revenue selection uses explicit agreement ID and stale expected ID",async()=>{
 const form=new FormData();
 for(const [k,v] of Object.entries({action:"edit",id:draft,title:"Plan",interestTerms:"Terms",expectedTitle:"Plan",expectedTerms:"Terms",revenueAgreementId:second,expectedRevenueAgreementId:relation}))form.set(k,v);
 const mutation=parseBankPlanForm(form);
 assert.equal(mutation.revenueAgreementId,second);assert.equal(mutation.expectedRevenueAgreementId,relation);
 assert.equal(await mutateBankPlan(context,partner,mutation,async(url,init)=>{
   const body=JSON.parse(init.body);assert.equal(body.revenueAgreementId,second);assert.equal(body.expectedRevenueAgreementId,relation);return new Response(null,{status:204});
 }),true);
 form.append("revenueAgreementId",relation);assert.equal(parseBankPlanForm(form),null);
 form.delete("revenueAgreementId");form.set("revenueAgreementId",second);form.delete("expectedRevenueAgreementId");assert.equal(parseBankPlanForm(form),null);
});
