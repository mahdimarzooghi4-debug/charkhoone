import test from "node:test";
import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {parseStructuredCollections,structuredCollectionPath,parseStructuredRequestForm,structuredCollectionStatus} from "../src/lib/structuredCollectionData.ts";
const contract="11111111-1111-4111-8111-111111111111",org="22222222-2222-4222-8222-222222222222",consent="33333333-3333-4333-8333-333333333333",request="44444444-4444-4444-8444-444444444444";
const schedule={scopeId:contract,items:Array.from({length:12},(_,i)=>({contractMonthNumber:i+1,dueAtUtc:new Date(Date.UTC(2026,i,1)).toISOString(),amountRial:i===1?"0":"101",requestId:null,paidRial:"0",confirmedAtUtc:null,canRequest:i===0}))};
const mutate=(index,change)=>({...schedule,items:schedule.items.map((row,i)=>i===index?{...row,...change}:row)});
test("structured schedule is exact 12 ordered scoped months, positive due request, zero share never payable",()=>{
 assert.deepEqual(parseStructuredCollections(schedule,contract),schedule);
 assert.equal(parseStructuredCollections(schedule,consent),null);
 assert.equal(parseStructuredCollections({...schedule,items:schedule.items.slice(0,11)},contract),null);
 assert.equal(parseStructuredCollections({...schedule,items:[...schedule.items].reverse()},contract),null);
 assert.equal(parseStructuredCollections({...schedule,balance:"123"},contract),null);
 for(const [index,change] of [[1,{canRequest:true}],[1,{requestId:request}],[2,{canRequest:true}],[0,{amountRial:"1.01"}],[0,{paidRial:"10"}],[0,{paidRial:"101"}],[0,{requestId:request,canRequest:true}],[1,{dueAtUtc:schedule.items[0].dueAtUtc}],[0,{confirmedAtUtc:"2026-01-01T10:00:00Z"}]]){
  assert.equal(parseStructuredCollections(mutate(index,change),contract),null);
 }
});
test("request remains pending until full exact provider-confirmed amount and timestamp; next month only after prior positive confirmed",()=>{
 const pending=mutate(0,{requestId:request,canRequest:false});
 assert.ok(parseStructuredCollections(pending,contract));assert.equal(structuredCollectionStatus(pending.items[0]),"درخواست ثبت‌شده؛ در انتظار پرداخت");
 const paid=mutate(0,{requestId:request,paidRial:"101",confirmedAtUtc:"2026-01-02T10:00:00Z",canRequest:false});
 paid.items[2]={...paid.items[2],canRequest:true};
 assert.ok(parseStructuredCollections(paid,contract));assert.equal(structuredCollectionStatus(paid.items[0]),"پرداخت تأییدشده");
 assert.equal(structuredCollectionStatus(paid.items[1]),"سهم پرداخت ندارد");
 assert.equal(structuredCollectionStatus(paid.items[2]),"آماده ثبت درخواست پرداخت");
 paid.items[2]={...paid.items[2],canRequest:false,requestId:request};
 assert.equal(parseStructuredCollections(paid,contract),null);
});
const form=(obj)=>{const f=new FormData();for(const [k,v] of Object.entries(obj))f.append(k,v);return f;};
test("scope and month path exact; browser form carries no amount, source account or arbitrary provider path",()=>{
 const good={contractId:contract,month:"1",confirm:"yes"};
 assert.deepEqual(parseStructuredRequestForm(form(good),true),{scopeId:contract,month:1});
 assert.deepEqual(parseStructuredRequestForm(form({month:"12",confirm:"yes"}),false),{scopeId:null,month:12});
 for(const bad of [{...good,amountRial:"1"},{...good,month:"0"},{...good,month:"13"},{...good,month:"1e1"},{...good,confirm:"no"},{...good,contractId:"../../x"}])
  assert.equal(parseStructuredRequestForm(form(bad),true),null);
 assert.equal(parseStructuredRequestForm(form(good),false),null);
 const repeated=form(good);repeated.append("month","2");assert.equal(parseStructuredRequestForm(repeated,true),null);
 assert.equal(structuredCollectionPath("tenant",contract,null,1),"/api/v1/contracts/"+contract+"/structured-collections/1/request");
 assert.equal(structuredCollectionPath("organization",consent,org,null),"/api/v1/partners/organizations/"+org+"/cases/"+consent+"/structured-collections");
 assert.equal(structuredCollectionPath("organization",consent,null,1),null);
 assert.equal(structuredCollectionPath("tenant",contract,org,1),null);
 assert.equal(structuredCollectionPath("tenant",contract,null,13),null);
});
test("structured collection BFF defaults off, exact origin, rereads scope before and after no-body request",()=>{
 const read=p=>readFileSync(new URL(p,import.meta.url),"utf8");
 const api=read("../src/lib/structuredCollectionApi.ts");
 assert.match(api,/CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ENABLED==="true"/);assert.match(api,/CHARKHOONE_STRUCTURED_COLLECTIONS_WEB_ORIGIN/);
 assert.match(api,/if\(!item.canRequest\)return "not_available"/);assert.match(api,/reread\?\.requestId===id/);
 assert.match(api,/structured-collections\/\$\{month\}\/request`,"POST"\)/);
 assert.match(api,/method:month===null\?"GET":"POST"/);assert.doesNotMatch(api,/localStorage|body:|window\.location/);
 const tenant=read("../src/app/user/receive-pay/structured-collection-request/route.ts");
 const orgRoute=read("../src/app/partner/[kind]/[id]/cases/[consentId]/collections/request/route.ts");
 for(const route of [tenant,orgRoute]){
  assert.match(route,/request.headers.get\("origin"\)!==origin/);assert.match(route,/parseStructuredRequestForm/);
  assert.match(route,/length>4096/);assert.match(route,/request.formData/);assert.doesNotMatch(route,/amountRial|provider|localStorage/);
 }
 const proxy=read("../src/proxy.ts");assert.match(proxy,/path === "\/user\/receive-pay\/structured-collection-request"/);assert.match(proxy,/request.method !== "POST"/);
});

import "./structured-payout.test.mjs";
import "./bound-contribution.test.mjs";
