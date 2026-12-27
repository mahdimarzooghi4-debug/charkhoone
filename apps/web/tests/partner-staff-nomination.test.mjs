import test from "node:test";
import assert from "node:assert/strict";
import { requestPartnerStaffNominations, staffNominationPage } from "../src/lib/partnerStaffNominations.ts";

const P="11111111-1111-4111-8111-111111111111";
const OTHER="88888888-8888-4888-8888-888888888888";
const ID="22222222-2222-4222-8222-222222222222";
const USER="33333333-3333-4333-8333-333333333333";
const date="2026-12-24T00:00:00Z";
const row={id:ID,partnerId:P,userId:USER,nominatedAtUtc:date,cancelledAtUtc:null};
const context={enabled:true,authorization:"Bearer fixture.token",apiBaseUrl:"https://api.example.test",browserOrigin:"https://web.example.test",configuredBrowserOrigin:"https://web.example.test",allowLocalHttp:false};
const response=payload=>new Response(JSON.stringify(payload),{headers:{"content-type":"application/json"}});
const list={type:"list",page:1};
const nominate={type:"nominate",nominationId:ID,userId:USER};
const cancel={type:"cancel",nominationId:ID};
const page=(items=[row])=>({items,page:1,pageSize:25,hasMore:false});
function fixture(handler){let calls=[];return {calls,fetch:async(target,init)=>{calls.push({target:String(target),init});return handler(target,init);}};}

test("reads only the explicitly scoped partner namespace, with real Bearer forwarding and bounded pagination",async()=>{
  for(const [kind,resource] of [["bank","banks"],["organization","organizations"]]){
    const f=fixture(()=>response(page()));
    const result=await requestPartnerStaffNominations(context,kind,P,list,f.fetch);
    assert.deepEqual(result,{type:"list",page:page()});
    assert.equal(f.calls.length,1);
    const [{target,init}]=f.calls;
    assert.equal(target,"https://api.example.test/api/v1/partners/"+resource+"/"+P+"/staff-nominations?page=1&pageSize=25");
    assert.equal(init.headers.authorization,context.authorization);
    assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");assert.equal(init.method,"GET");
  }
  assert.equal(staffNominationPage("10000"),10000);assert.equal(staffNominationPage("10001"),1);assert.equal(staffNominationPage(["2","3"]),1);
});

test("disabled, malformed, missing or cross-origin mutation inputs never reach the API",async()=>{
  const f=fixture(()=>assert.fail("must not fetch"));
  for(const c of [
    {...context,enabled:false},{...context,authorization:null},{...context,authorization:"Basic foo"},
    {...context,apiBaseUrl:"http://internal"},{...context,apiBaseUrl:"https://api.example.test/path"},
    {...context,apiBaseUrl:"https://user@api.example.test"},{...context,apiBaseUrl:"https://api.example.test?x=1"},
  ]) assert.equal(await requestPartnerStaffNominations(c,"bank",P,list,f.fetch),null);
  for(const c of [
    {...context,browserOrigin:null},{...context,browserOrigin:"https://attacker.test"},
    {...context,configuredBrowserOrigin:"https://web.example.test/path"},
    {...context,configuredBrowserOrigin:"https://web.example.test/"},
  ]) assert.equal(await requestPartnerStaffNominations(c,"bank",P,nominate,f.fetch),null);
  for(const [kind,id,operation] of [["brokerage",P,list],["bank","../admin",list],["bank",P,{type:"list",page:10001}],
    ["bank",P,{...nominate,userId:"00000000-0000-0000-0000-000000000000"}],["bank",P,{...cancel,nominationId:"bad"}]])
    assert.equal(await requestPartnerStaffNominations(context,kind,id,operation,f.fetch),null);
  assert.equal(f.calls.length,0);
});

test("mutation requests use only existing idempotent nomination and empty-body cancellation contracts",async()=>{
  const f=fixture((target,init)=>response(init.method==="POST"?{...row,cancelledAtUtc:date}:row));
  assert.deepEqual(await requestPartnerStaffNominations(context,"bank",P,nominate,f.fetch),{type:"nominate",entry:row});
  assert.deepEqual(await requestPartnerStaffNominations(context,"bank",P,nominate,f.fetch),{type:"nominate",entry:row});
  assert.equal(f.calls[0].target,f.calls[1].target);assert.equal(f.calls[0].init.body,JSON.stringify({userId:USER}));
  assert.equal(f.calls[0].init.method,"PUT");assert.match(f.calls[0].target,new RegExp("/staff-nominations/"+ID+"$"));
  assert.deepEqual(await requestPartnerStaffNominations(context,"organization",P,cancel,f.fetch),{type:"cancel",entry:{...row,cancelledAtUtc:date}});
  assert.equal(f.calls[2].init.method,"POST");assert.equal(f.calls[2].init.body,undefined);assert.equal(f.calls[2].init.headers["content-type"],undefined);
  assert.equal(f.calls[2].target,"https://api.example.test/api/v1/partners/organizations/"+P+"/staff-nominations/"+ID+"/cancel");
});

test("denied, unavailable, wrong-partner, cancelled-list, malformed and duplicate records fail closed",async()=>{
  for(const payload of [page([{...row,partnerId:OTHER}]),page([{...row,cancelledAtUtc:date}]),page([row,row]),{...page(),page:2},{...page(),hasMore:"yes"}]){
    const f=fixture(()=>response(payload));
    assert.equal(await requestPartnerStaffNominations(context,"bank",P,list,f.fetch),null);
  }
  for(const status of [401,403,404,409,429,503]) {
    const f=fixture(()=>new Response("{}",{status}));
    assert.equal(await requestPartnerStaffNominations(context,"bank",P,list,f.fetch),null);
    assert.equal(await requestPartnerStaffNominations(context,"bank",P,nominate,f.fetch),null);
  }
  for(const payload of [{...row,partnerId:OTHER},{...row,id:OTHER},{...row,userId:OTHER},{...row,cancelledAtUtc:date}]){
    const f=fixture(()=>response(payload));
    assert.equal(await requestPartnerStaffNominations(context,"bank",P,nominate,f.fetch),null);
  }
  assert.equal(await requestPartnerStaffNominations(context,"bank",P,cancel,fixture(()=>response(row)).fetch),null);
  assert.equal(await requestPartnerStaffNominations(context,"bank",P,list,async()=>{throw Error("network");}),null);
});

const workspace={partnerId:P,canList:true,canNominate:false,canCancel:true,items:[{id:ID,displayName:"مریم احمدی",nominatedAtUtc:date}],page:1,pageSize:25,hasMore:false,nominationCandidatesAvailable:false};
test("scoped staff workspace exposes names only under list authority and keeps nomination fail-closed",async()=>{
 const operation={type:"workspace",page:1};const f=fixture(()=>response(workspace));
 assert.deepEqual(await requestPartnerStaffNominations(context,"organization",P,operation,f.fetch),{type:"workspace",workspace});assert.equal(f.calls[0].target,"https://api.example.test/api/v1/partners/organizations/"+P+"/staff-nominations/workspace?page=1");
 for(const payload of [{...workspace,partnerId:OTHER},{...workspace,canList:false},{...workspace,items:[{...workspace.items[0],displayName:USER}]},{...workspace,items:[{...workspace.items[0],displayName:"09123456789"}]},{...workspace,nominationCandidatesAvailable:true}])assert.equal(await requestPartnerStaffNominations(context,"organization",P,operation,fixture(()=>response(payload)).fetch),null);
 const nominateOnly={...workspace,canList:false,canNominate:true,canCancel:false,items:[]};assert.deepEqual(await requestPartnerStaffNominations(context,"organization",P,operation,fixture(()=>response(nominateOnly)).fetch),{type:"workspace",workspace:nominateOnly});
 assert.equal(await requestPartnerStaffNominations({...context,enabled:false},"organization",P,operation,fixture(()=>assert.fail("must not fetch")).fetch),null);
});

test("staff candidates are exact admitted records and preparation never sends a role or arbitrary scope",async()=>{
 const candidate={id:USER,displayName:"مریم احمدی",mobileSuffix:"1234"};
 const scoped={...workspace,canNominate:true,canPrepareAccounts:true,nominationCandidatesAvailable:true,candidates:[candidate]};
 assert.deepEqual(await requestPartnerStaffNominations(context,"bank",P,{type:"workspace",page:1},fixture(()=>response(scoped)).fetch),{type:"workspace",workspace:scoped});
 for(const bad of [{...scoped,canNominate:false},{...scoped,canPrepareAccounts:false},{...scoped,candidates:[{...candidate,mobileSuffix:"09120001234"}]}]){
   assert.equal(await requestPartnerStaffNominations(context,"bank",P,{type:"workspace",page:1},fixture(()=>response(bad)).fetch),null);
 }
 const prepare={type:"prepare",nominationId:ID,username:"staff",mobile:"09120000001",firstName:"مریم",lastName:"احمدی"};
 const f=fixture(()=>response({id:ID,partnerId:P,state:"created"}));
 assert.deepEqual(await requestPartnerStaffNominations(context,"organization",P,prepare,f.fetch),{type:"prepare",id:ID});
 assert.deepEqual(JSON.parse(f.calls[0].init.body),{category:"organization-staff",partnerId:P,username:"staff",mobile:"09120000001",firstName:"مریم",lastName:"احمدی"});
 assert.equal(f.calls[0].target,"https://api.example.test/api/v1/partners/organizations/"+P+"/staff-provisioning/"+ID);
 const n=fixture(()=>response(row));
 assert.deepEqual(await requestPartnerStaffNominations(context,"bank",P,{type:"nominateCandidate",nominationId:ID,provisioningId:USER},n.fetch),{type:"nominateCandidate",id:ID});
 assert.deepEqual(JSON.parse(n.calls[0].init.body),{provisioningId:USER});
});

import {parseScopedStaffPreparationPage} from "../src/lib/partnerStaffNominations.ts";
test("bank and organization manager lifecycle lists only scoped masked preparations and uses same-origin exact requests",async()=>{
 const item={id:ID,staffDisplayName:"کارمند نمونه",mobileSuffix:"4567",state:"created",activationState:"not_started",accountBound:false};
 const data={partnerId:P,page:1,hasMore:false,items:[item]};
 assert.deepEqual(parseScopedStaffPreparationPage(data,P,1),data);
 assert.equal(parseScopedStaffPreparationPage({...data,partnerId:OTHER},P,1),null);
 assert.equal(parseScopedStaffPreparationPage({...data,items:[{...item,mobile:"09121234567"}]},P,1),null);
 for(const [kind,resource] of [["bank","banks"],["organization","organizations"]]){
   const f=fixture(()=>response(data));
   assert.deepEqual(await requestPartnerStaffNominations(context,kind,P,{type:"preparations",page:1},f.fetch),{type:"preparations",preparations:data});
   assert.equal(f.calls[0].target,"https://api.example.test/api/v1/partners/"+resource+"/"+P+"/staff-provisioning?page=1");
   assert.equal(await requestPartnerStaffNominations({...context,browserOrigin:"https://other.example.test"},kind,P,{type:"activate",nominationId:ID},()=>assert.fail("cross-origin")),null);
   const grant=fixture(()=>response({id:ID,partnerId:P,state:"created",activationState:"activated",mobileVerified:true,passwordConfirmed:true}));
   assert.deepEqual(await requestPartnerStaffNominations(context,kind,P,{type:"activate",nominationId:ID},grant.fetch),{type:"activate",id:ID});
   assert.equal(grant.calls[0].target,"https://api.example.test/api/v1/partners/"+resource+"/"+P+"/staff-provisioning/"+ID+"/activate");
   assert.equal(grant.calls[0].init.body,undefined);
   const bind=fixture(()=>new Response(null,{status:204}));
   assert.deepEqual(await requestPartnerStaffNominations(context,kind,P,{type:"bind",nominationId:ID},bind.fetch),{type:"bind",id:ID});
 }
});
