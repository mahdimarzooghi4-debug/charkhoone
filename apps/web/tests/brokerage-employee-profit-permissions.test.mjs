import {test} from "node:test";
import assert from "node:assert/strict";
import {parseEmployeeProfitGrants,requestEmployeeProfitGrant} from "../src/lib/brokerageEmployeeProfitPermissions.ts";
const brokerage="11111111-1111-1111-1111-111111111111",employee="22222222-2222-2222-2222-222222222222",other="33333333-3333-3333-3333-333333333333";
const value={brokerageId:brokerage,canGrant:true,eligibleUserIds:[employee],items:[{userId:employee,capability:"profits.report",granted:true},{userId:employee,capability:"resources.read",granted:false}]};
const config={enabled:true,authorization:"Bearer abc.def.ghi",apiOrigin:new URL("https://api.example/"),browserOrigin:"https://char-khoone.ir",configuredBrowserOrigin:"https://char-khoone.ir"};
test("manager profit permissions parse independently, reject foreign, duplicate, malformed and unrecognized authority",()=>{
 assert.deepEqual(parseEmployeeProfitGrants(value,brokerage),value);
 assert.equal(parseEmployeeProfitGrants(value,other),null);
 assert.equal(parseEmployeeProfitGrants({...value,items:[...value.items,value.items[0]]},brokerage),null);
 assert.equal(parseEmployeeProfitGrants({...value,items:[{userId:other,capability:"profits.request",granted:true}]},brokerage),null);
 assert.equal(parseEmployeeProfitGrants({...value,items:[{userId:employee,capability:"payments.execute",granted:true}]},brokerage),null);
 assert.equal(parseEmployeeProfitGrants({...value,items:[{...value.items[0],sourceAccount:"not-allowed"}]},brokerage),null);
 assert.equal(parseEmployeeProfitGrants({...value,eligibleUserIds:[employee,employee]},brokerage),null);
});
test("mutation proxy accepts only exact allowlisted operation with matching origin and 204",async()=>{
 let calls=0;
 const operation={type:"grant",userId:employee,capability:"profits.request"};
 const fetcher=async(url,request)=>{
  calls++;assert.equal(url.toString(),"https://api.example/api/v1/brokerages/"+brokerage+"/staff/"+employee+"/profit-access/profits.request");
  assert.equal(request.method,"PUT");assert.equal(request.headers.authorization,config.authorization);assert.equal(request.redirect,"error");
  assert.equal(request.body,undefined);return new Response(null,{status:204});
 };
 assert.deepEqual(await requestEmployeeProfitGrant(config,brokerage,operation,fetcher),{type:"grant"});
 assert.equal(await requestEmployeeProfitGrant({...config,browserOrigin:"https://foreign.example"},brokerage,operation,fetcher),null);
 assert.equal(await requestEmployeeProfitGrant(config,brokerage,{...operation,capability:"payments.execute"},fetcher),null);
 assert.equal(await requestEmployeeProfitGrant(config,brokerage,{...operation,capability:"profits.report/../execute"},fetcher),null);
 assert.equal(await requestEmployeeProfitGrant({...config,enabled:false},brokerage,operation,fetcher),null);
 assert.equal(calls,1);
 assert.equal(await requestEmployeeProfitGrant(config,brokerage,operation,async()=>new Response(null,{status:200})),null);
});
test("list and revoke requests stay scoped, no client body or payment action",async()=>{
 const list=await requestEmployeeProfitGrant(config,brokerage,{type:"list"},async(url,request)=>{
  assert.equal(url.pathname,"/api/v1/brokerages/"+brokerage+"/staff/employee-profit-grants");assert.equal(request.method,"GET");
  return Response.json(value);
 });
 assert.deepEqual(list,{type:"list",data:value});
 const revoke=await requestEmployeeProfitGrant(config,brokerage,{type:"revoke",userId:employee,capability:"profits.report"},async(url,request)=>{
  assert.equal(url.pathname,"/api/v1/brokerages/"+brokerage+"/staff/"+employee+"/profit-access/profits.report/revoke");
  assert.equal(request.method,"POST");assert.equal(request.body,undefined);return new Response(null,{status:204});
 });
 assert.deepEqual(revoke,{type:"revoke"});
});
