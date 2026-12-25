import test from 'node:test';
import assert from 'node:assert/strict';
import {callbackDestination,completeMobileAuthorization} from '../src/auth/mobileAuthorization.ts';

test('native callback waits for browser response and secure token storage, then sends customer home',async()=>{
 let release; const gate=new Promise(r=>{release=r}); const calls=[];
 const promise=completeMobileAuthorization({result:{type:'success',params:{state:'expected',code:'code'}},state:'expected',verifier:'verifier',exchange:async(c,v)=>{calls.push([c,v]);return 'token'},persist:async token=>{calls.push(token);await gate}});
 assert.equal(callbackDestination('unauthenticated',true),'wait'); assert.equal(callbackDestination('loading',false),'wait');
 await Promise.resolve(); assert.deepEqual(calls,[['code','verifier'],'token']); release(); assert.equal(await promise,'authenticated'); assert.equal(callbackDestination('authenticated',false),'home');
});
test('unsolicited link, mismatched state, missing verifier/code and OAuth errors never exchange or persist',async()=>{
 let calls=0; const exchange=async()=>{calls++;return 'token'},persist=async()=>{calls++};
 for(const row of [{result:{type:'success',params:{state:'other',code:'x'}},state:'expected',verifier:'v'},{result:{type:'success',params:{state:'expected',code:'x'}},state:'expected'},{result:{type:'success',params:{state:'expected'}},state:'expected',verifier:'v'},{result:{type:'error',params:{error:'invalid_scope',code:'x'}},state:'expected',verifier:'v'}]) assert.equal(await completeMobileAuthorization({...row,exchange,persist}),'invalid');
 assert.equal(await completeMobileAuthorization({result:{type:'cancel'},state:'expected',verifier:'v',exchange,persist}),'cancelled'); assert.equal(calls,0); assert.equal(callbackDestination('unauthenticated',false),'login'); assert.equal(callbackDestination('config-error',false),'login');
});
test('exchange or secure-store failure is never reported as authentication',async()=>{
 const args={result:{type:'success',params:{state:'s',code:'c'}},state:'s',verifier:'v'};
 await assert.rejects(completeMobileAuthorization({...args,exchange:async()=>{throw Error('exchange')},persist:async()=>assert.fail()}));
 await assert.rejects(completeMobileAuthorization({...args,exchange:async()=> 't',persist:async()=>{throw Error('store')}}));
});
