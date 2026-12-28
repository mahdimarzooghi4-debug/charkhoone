import test from "node:test";
import assert from "node:assert/strict";
import {parsePayoutSchedule,structuredPayoutPath,parsePayoutForm,payoutStatus,adminStructuredPayoutAllowed} from "../src/lib/structuredPayoutData.ts";
const contract="11111111-1111-4111-8111-111111111111",other="22222222-2222-4222-8222-222222222222",requestId="33333333-3333-4333-8333-333333333333";
const schedule={scopeId:contract,items:Array.from({length:24},(_,i)=>({contractMonthNumber:Math.floor(i/2)+1,purpose:i%2?"OwnerPayout":"BankRemittance",dueAtUtc:new Date(Date.UTC(2026,Math.floor(i/2),1)).toISOString(),amountRial:i===1?"0":"101",paidRial:"0",requestId:null,confirmedAtUtc:null,canRequest:i===0||i===2}))};
const edit=(index,change)=>({...schedule,items:schedule.items.map((row,i)=>i===index?{...row,...change}:row)});
test("admin payout schedule exact 24 ordered scope and independent purposes",()=>{
 assert.deepEqual(parsePayoutSchedule(schedule,contract),schedule);
 assert.equal(parsePayoutSchedule(schedule,other),null);
 assert.equal(parsePayoutSchedule({...schedule,items:schedule.items.slice(1)},contract),null);
 for(const [i,change] of [[0,{purpose:"TenantMonthly"}],[0,{amountRial:"1.01"}],[1,{canRequest:true}],[0,{paidRial:"100"}],[0,{paidRial:"101"}],[0,{requestId}],[0,{confirmedAtUtc:schedule.items[0].dueAtUtc}],[0,{amountRial:101}]])
 assert.equal(parsePayoutSchedule(edit(i,change),contract),null);
 const pending=edit(0,{requestId,canRequest:false});assert.ok(parsePayoutSchedule(pending,contract));assert.match(payoutStatus(pending.items[0]),/در انتظار پرداخت/);
 const confirmed=edit(0,{requestId,paidRial:"101",confirmedAtUtc:"2026-01-02T10:00:00Z",canRequest:false});assert.ok(parsePayoutSchedule(confirmed,contract));assert.equal(payoutStatus(confirmed.items[0]),"پرداخت تأییدشده");
 confirmed.items[2]={...confirmed.items[2],requestId,canRequest:false};assert.equal(parsePayoutSchedule(confirmed,contract),null);
});
const form=(obj)=>{const f=new FormData();for(const [k,v] of Object.entries(obj))f.append(k,v);return f;};
test("payout form and exact API transport reject arbitrary amount, purpose, scope and method",()=>{
 const good={contractId:contract,month:"12",purpose:"OwnerPayout",confirm:"yes"};
 assert.deepEqual(parsePayoutForm(form(good)),{contractId:contract,month:12,purpose:"OwnerPayout"});
 for(const bad of [{...good,amountRial:"1"},{...good,month:"13"},{...good,month:"1e1"},{...good,purpose:"TenantMonthly"},{...good,contractId:"../x"},{...good,confirm:"no"}])assert.equal(parsePayoutForm(form(bad)),null);
 const repeated=form(good);repeated.append("purpose","BankRemittance");assert.equal(parsePayoutForm(repeated),null);
 const path=structuredPayoutPath(contract,12,"OwnerPayout");assert.equal(path,"/api/v1/admin/contracts/"+contract+"/structured-payouts/12/OwnerPayout/request");
 const u=new URL(path,"https://example.test");const previous=process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED;
 try{delete process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED;assert.equal(adminStructuredPayoutAllowed(u,{method:"POST"}),false);
 process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED="true";assert.equal(adminStructuredPayoutAllowed(u,{method:"POST"}),true);
 assert.equal(adminStructuredPayoutAllowed(u,{}),false);assert.equal(adminStructuredPayoutAllowed(u,{method:"POST",body:"{}"}),false);
 assert.equal(adminStructuredPayoutAllowed(new URL(u+"?amount=10"),{method:"POST"}),false);
 assert.equal(adminStructuredPayoutAllowed(new URL(structuredPayoutPath(contract,null,null),"https://example.test"),{}),true);
 }finally{if(previous===undefined)delete process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED;else process.env.CHARKHOONE_STRUCTURED_PAYOUTS_WEB_ENABLED=previous;}
});
test("bank interest displays exact gross, retained share and net without calling a request paid",()=>{
 const q={agreementReference:"Fixture",ratePercent:"2",grossRial:"50000000",shareRial:"1000000",netRial:"49000000"};
 const valid=edit(0,{amountRial:q.netRial,bankShare:q,bankSharePending:false,canRequest:true});
 assert.equal(parsePayoutSchedule(valid,contract).items[0].bankShare.netRial,"49000000");
 assert.equal(parsePayoutSchedule(edit(0,{amountRial:q.grossRial,bankShare:q}),contract),null);
 assert.equal(parsePayoutSchedule(edit(0,{amountRial:q.netRial,bankShare:{...q,shareRial:"1"}}),contract),null);
 const queued=edit(0,{amountRial:q.netRial,bankShare:q,requestId,canRequest:false});assert.match(payoutStatus(parsePayoutSchedule(queued,contract).items[0]),/در انتظار پرداخت/);
});
