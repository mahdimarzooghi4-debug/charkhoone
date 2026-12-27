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
