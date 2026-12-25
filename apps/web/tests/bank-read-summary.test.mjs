import test from "node:test";
import assert from "node:assert/strict";
import { requestBankReadPage, parseBankReadPage } from "../src/lib/bankReadSummary.ts";
const partner="aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",foreign="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
const plan={planId:foreign,version:"v1",title:"Persisted plan",scope:"Public",status:"Published",interestTerms:"Exact terms",termMonths:12,applications:[{status:"PropertyContractPending",count:2}]};
const response={partnerId:partner,bankId:"bank-exact",bankName:"Real registered fixture",page:1,pageSize:20,hasMore:false,items:[plan]};
const context={enabled:true,authorization:"Bearer test-fixture",apiBaseUrl:"https://example.invalid/",allowLocalHttp:false};
test("scoped HTTPS read has no fallback and no redirect; flags and bearer gate before network",async()=>{
 const fetcher=async(url,init)=>{
  assert.equal(url.origin,"https://example.invalid");assert.equal(url.pathname,`/api/v1/partners/banks/${partner}/read-summary`);
  assert.equal(url.search,"?page=1&pageSize=20");assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");
  assert.equal(init.headers.authorization,"Bearer test-fixture");assert.equal(init.method,"GET");
  return Response.json(response);
 };
 assert.deepEqual(await requestBankReadPage(context,partner,1,fetcher),response);
 const notCalled=()=>{assert.fail("unsafe network call");};
 for(const cfg of [{...context,enabled:false},{...context,authorization:null},{...context,apiBaseUrl:"http://other.invalid/"}]){
   assert.equal(await requestBankReadPage(cfg,partner,1,notCalled),null);
 }
 assert.equal(await requestBankReadPage(context,partner,1,async()=>new Response(null,{status:404})),null);
});
test("wrong partner, duplicate versions, invalid counts and unrecognized status fail closed",()=>{
 assert.equal(parseBankReadPage(response,foreign,1),null);
 assert.equal(parseBankReadPage({...response,items:[plan,plan]},partner,1),null);
 assert.equal(parseBankReadPage({...response,items:[{...plan,applications:[{status:"FakeApproved",count:2}]}]},partner,1),null);
 assert.equal(parseBankReadPage({...response,items:[{...plan,applications:[{status:"PropertyContractPending",count:-1}]}]},partner,1),null);
 assert.deepEqual(parseBankReadPage({...response,items:[{...plan,applicantId:"private"}]},partner,1),response);
});

import { bankReadAuthorization, requestAccessibleBanks, parseAccessibleBanks, requestBankReferences, parseBankRequestPage } from "../src/lib/bankReadSummary.ts";
test("ingress mode uses only proxy-forwarded token and permits only approved internal HTTP origin",async()=>{
 const headers=new Headers({authorization:"Bearer attacker", "x-forwarded-access-token":"fixture.forwarded"});
 assert.equal(bankReadAuthorization(headers,true),"Bearer fixture.forwarded");
 assert.equal(bankReadAuthorization(new Headers({authorization:"Bearer attacker"}),true),null);
 assert.equal(bankReadAuthorization(headers,false),"Bearer attacker");
 for(const apiBaseUrl of ["http://api:8080/path","http://api.evil:8080","http://api:8081","http://user@api:8080","http://api:8080/?x=1"]){
   assert.equal(await requestBankReadPage({...context,apiBaseUrl,allowInternalApiHttp:true},partner,1,()=>assert.fail("unexpected fetch")),null);
 }
 assert.equal(await requestBankReadPage({...context,apiBaseUrl:"http://api:8080"},partner,1,()=>assert.fail("unexpected fetch")),null);
 assert.deepEqual(await requestBankReadPage({...context,apiBaseUrl:"http://api:8080",allowInternalApiHttp:true},partner,1,
  async(url)=>{assert.equal(url.origin,"http://api:8080");return Response.json(response);}),response);
});
test("only current scoped available bank or none, not directory-wide data",async()=>{
 const entries=[{partnerId:partner,bankId:"bank-exact",bankName:"Real fixture"}];
 assert.deepEqual(await requestAccessibleBanks(context,async(url)=>{assert.equal(url.pathname,"/api/v1/partners/banks/accessible");return Response.json(entries);}),entries);
 assert.deepEqual(parseAccessibleBanks([]),[]);assert.equal(parseAccessibleBanks([...entries,...entries]),null);
 assert.equal(await requestAccessibleBanks({...context,enabled:false},()=>assert.fail("unexpected network")),null);
});
test("request reference response limited to exact partner, three bank phase statuses, dates and identifiers",async()=>{
 const row={applicationId:"cccccccc-cccc-cccc-cccc-cccccccccccc",planId:foreign,planTitle:"Exact title",version:"v1",status:"BankApprovalPending",createdAtUtc:"2026-12-25T00:00:00Z"};
 const refs={partnerId:partner,bankId:"bank-exact",bankName:"Real registered fixture",page:1,pageSize:20,hasMore:false,items:[row]};
 assert.deepEqual(await requestBankReferences(context,partner,1,async(url)=>{
  assert.equal(url.pathname,`/api/v1/partners/banks/${partner}/request-references`);return Response.json(refs);
 }),refs);
 for(const status of ["Draft","PropertyContractPending","Rejected","ExternalCheckIndeterminate"]){
   assert.equal(parseBankRequestPage({...refs,items:[{...row,status}]},partner,1),null);
 }
 assert.equal(parseBankRequestPage(refs,foreign,1),null);
 assert.equal(parseBankRequestPage({...refs,items:[row,row]},partner,1),null);
 assert.deepEqual(parseBankRequestPage({...refs,items:[{...row,phone:"private",requestedAmount:"0"}]},partner,1),refs);
});
