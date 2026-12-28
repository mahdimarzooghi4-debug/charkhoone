import test from "node:test";
import assert from "node:assert/strict";
import { brokerageAuthorization,brokerageApiOrigin } from "../src/lib/brokerageWebTransport.ts";
import { readFileSync } from "node:fs";
import { parseBrokerageOverview, parseOwnBrokeragePage, parseBrokerageAgreementPage, brokerageId, brokeragePageNumber } from "../src/lib/brokeragePortalData.ts";
const read = file => readFileSync(new URL(file, import.meta.url), "utf8");
const own="11111111-1111-4111-8111-111111111111";
const foreign="22222222-2222-4222-8222-222222222222";
const agreementId="33333333-3333-4333-8333-333333333333";

test("page and partner IDs are strict, bounded and own-list parser drops unrelated fields",()=>{
  for (const x of ["", "0", "-1", "01", "1.2", "1e2", "10001", ["1"]]) assert.equal(brokeragePageNumber(x),null);
  assert.equal(brokeragePageNumber(undefined),1);assert.equal(brokeragePageNumber("10000"),10000);
  assert.equal(brokerageId("00000000-0000-0000-0000-000000000000"),false);
  const row={brokerageId:own,name:"کارگزاری",fundBalance:"fake",otherName:"foreign"};
  assert.deepEqual(parseOwnBrokeragePage({page:1,hasMore:false,items:[row]},1),{page:1,hasMore:false,items:[{brokerageId:own,name:"کارگزاری"}]});
  assert.equal(parseOwnBrokeragePage({page:1,hasMore:false,items:[row,row]},1),null);
  assert.equal(parseOwnBrokeragePage({page:1,hasMore:true,items:[row]},1),null);
});

test("overview accepts only matched brokerage and internally consistent actual roster counts",()=>{
  const value={brokerageId:own,name:"کارگزاری",staffCount:4,activeStaffCount:3,activeManagerCount:1,agreementReadAvailable:false,receivedRial:"private"};
  assert.equal(parseBrokerageOverview(value,foreign),null);
  assert.equal(parseBrokerageOverview({...value,activeStaffCount:5},own),null);
  assert.equal(parseBrokerageOverview({...value,activeManagerCount:0},own),null);
  assert.equal(parseBrokerageOverview({...value,agreementReadAvailable:"true"},own),null);
  assert.deepEqual(parseBrokerageOverview(value,own),{brokerageId:own,name:"کارگزاری",staffCount:4,activeStaffCount:3,activeManagerCount:1,agreementReadAvailable:false});
});

test("agreement payload retains exact fractional rate and dates; no balances or receipt details",()=>{
  const row={agreementId,contractReference:"قرارداد ۱",ratePercent:"12.3456",startsOn:"2026-01-01",endsOn:null,receipt:"private",amountRial:"123"};
  const value={brokerageId:own,name:"کارگزاری",page:1,hasMore:false,items:[row]};
  const result=parseBrokerageAgreementPage(value,own,1);
  assert.deepEqual(result.items,[{agreementId,contractReference:"قرارداد ۱",ratePercent:"12.3456",startsOn:"2026-01-01",endsOn:null}]);
  assert.equal(parseBrokerageAgreementPage(value,foreign,1),null);
  assert.equal(parseBrokerageAgreementPage(value,own,2),null);
  for (const invalid of [{ratePercent:"100.0001"},{ratePercent:"-1"},{ratePercent:"2e1"},{startsOn:"2026-02-31"},{endsOn:"2025-12-31"},{agreementId:"not-id"}]) {
    assert.equal(parseBrokerageAgreementPage({...value,items:[{...row,...invalid}]},own,1),null);
  }
});

test("protected portal uses signed bearer, exact default-off gates, read-only no-store calls and never fixture routing",()=>{
  const api=read("../src/app/partner/brokerage/portalApi.ts");
  assert.match(api,/CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED !== "true"/);
  assert.match(api,/CHARKHOONE_BROKERAGE_AGREEMENTS_WEB_ENABLED!=="true"/);
  assert.match(api,/brokerageAuthorization\(ingress,development/);
  assert.match(api,/method:"GET",headers:\{authorization,accept:"application\/json"\},cache:"no-store",redirect:"error"/);
  assert.doesNotMatch(api, /method:"(?:PUT|DELETE|PATCH)"|localStorage|fixture/);
  assert.match(api,/initial-activation\/confirm/);
  assert.match(api,/h.get\("origin"\)!=="https:\/\/char-khoone.ir"/);
  for (const file of ["page.tsx","[id]/page.tsx","[id]/agreements/page.tsx","BrokeragePortalFrame.tsx"]) {
    const code=read(`../src/app/partner/brokerage/${file}`);
    assert.doesNotMatch(code, /href=["']\/brokerage(?:\/|["\'])|caseRows|preview-transactions|baseUsers/);
  }
});

test("isolated brokerage issuer token rejects header spoof and public HTTP",()=>{
 assert.equal(brokerageAuthorization(true,false,"Bearer forged","fixture.token"),"Bearer fixture.token");
 assert.equal(brokerageAuthorization(true,false,"Bearer forged",null),null);
 assert.equal(brokerageAuthorization(false,false,"Bearer forged","fixture.token"),null);
 assert.equal(brokerageAuthorization(false,true,"Bearer dev",null),"Bearer dev");
 assert.equal(brokerageApiOrigin("http://api:8080",true,false)?.origin,"http://api:8080");
 for(const value of ["http://other:8080","http://api:8080/x","https://user@api:8080"]) assert.equal(brokerageApiOrigin(value,true,false),null);
 const conf=read("../../../deploy/nginx/brokerage-routes.conf");assert.match(conf,/proxy_set_header Authorization ""/);assert.match(conf,/proxy_set_header X-Forwarded-Access-Token ""/);
 const admin=read("../src/app/admin/api/partners/brokerage-people/route.ts");assert.match(admin,/form.get\("confirm"\)!=="true"/);
});

test("brokerage scoped product presentation uses real scoped metrics, Persian visible digits and left arrows",()=>{
 const frame=read("../src/app/partner/brokerage/BrokeragePortalFrame.tsx");
 const home=read("../src/app/partner/brokerage/[id]/page.tsx");
 const settings=read("../src/app/partner/brokerage/[id]/[section]/page.tsx");
 const agreements=read("../src/app/partner/brokerage/[id]/agreements/page.tsx");
 assert.match(frame,/M15 5l-7 7 7 7/);
 assert.match(frame,/toLocaleString\("fa-IR"\)/);
 assert.match(home,/value=\{data\.staffCount\}/);
 assert.match(home,/value=\{data\.activeStaffCount\}/);
 assert.match(home,/value=\{data\.activeManagerCount\}/);
 assert.match(settings,/staffAccess!==null\?<Link/);
 assert.match(read("../src/app/partner/brokerage/[id]/staff/staffApi.ts"),/CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED !== "true"/);
 assert.match(agreements,/brokerageDisplayText\(item\.contractReference/);
 assert.doesNotMatch(frame+home+settings,/dashboard-avatar\.png|fundBalance|receivedRial/);
});

test("second visual pass provides distinct line icons and keeps the actual staff action gated",()=>{
 const frame=read("../src/app/partner/brokerage/BrokeragePortalFrame.tsx");
 const home=read("../src/app/partner/brokerage/[id]/page.tsx");
 assert.match(frame,/iconPaths:Record<SidebarIconName,string>/);
 assert.match(frame,/icon:"cases",section:"cases"/);
 assert.match(frame,/icon:"payments",section:"receive-transfer"/);
 assert.match(home,/staffAccess=await staffRequest\(id\)/);
 assert.match(home,/staffAccess!==null&&<Link/);
 assert.doesNotMatch(home,/href=\{base\+"\/[^"]*(?:execute|settle|submit|create)/);
});

import {brokerageHumanName,brokerageNameFromVerifiedAuthorization,identifyBrokerageStaff} from "../src/lib/brokerageDisplay.ts";
test("brokerage human name display rejects identifiers and ambiguous staff cannot be selected",()=>{
 const token=claims=>"Bearer e30."+Buffer.from(JSON.stringify(claims)).toString("base64url")+".sig";
 assert.equal(brokerageNameFromVerifiedAuthorization(token({given_name:"مریم",family_name:"احمدی"})),"مریم احمدی");
 for(const name of ["staff@example.test","مریم 09123456789","مریم 11111111-1111-4111-8111-111111111111","09123456789"]) {
  assert.equal(brokerageHumanName(name),null);assert.equal(brokerageNameFromVerifiedAuthorization(token({name})),null);
 }
 const one={userId:"one",name:"مریم احمدی",role:"viewer"};const two={userId:"two",name:"مریم  احمدی",role:"operations"};
 assert.equal(identifyBrokerageStaff([one],"one"),one);assert.equal(identifyBrokerageStaff([one,two],"one"),null);assert.equal(identifyBrokerageStaff([one,{...two,name:null}],"two"),null);assert.equal(identifyBrokerageStaff([{...one,role:"manager"}],"one"),null);
});

test("staff route uses the scoped overview and same partner frame",()=>{
 const page=read("../src/app/partner/brokerage/[id]/staff/page.tsx");
 assert.match(page,/Promise.all\(\[staffRequest\(id\), getBrokerageOverview\(id\)\]\)/);
 assert.match(page,/<BrokeragePortalFrame partner=\{partner\} active="settings">/);
 assert.match(page,/if \(!staff \|\| !partner\) notFound\(\)/);
});

test("a centrally approved exact pending first entry uses same-origin POST, not GET mutation",()=>{
 const page=read("../src/app/partner/brokerage/page.tsx");
 const client=read("../src/app/partner/brokerage/CompleteAuthorizedEntry.tsx");
 assert.match(page,/const pending=await readOwnPendingActivation\(\)/);
 assert.match(page,/"use server";const done=await confirmBrokerageActivation/);
 assert.match(client,/requestSubmit\(\)/);
 assert.match(client,/action=\{complete\}/);
 assert.doesNotMatch(client,/fetch\(|localStorage|onClick/);
});

import {parseBrokerageStaffPreparationPage,parseBrokerageStaffPreparationForm,requestBrokerageStaffPreparation} from "../src/lib/brokerageStaffProvisioning.ts";
test("brokerage manager preparation form requires exact confirmation, manager-free fields and mobile canonicalization",()=>{
 const form=new FormData();
 for(const [k,v] of Object.entries({requestId:agreementId,firstName:"مریم",lastName:"احمدی",username:"maryam.staff",mobile:"۰۹۱۲۱۲۳۴۵۶۷",confirm:"yes"}))form.set(k,v);
 assert.deepEqual(parseBrokerageStaffPreparationForm(form),{requestId:agreementId,firstName:"مریم",lastName:"احمدی",username:"maryam.staff",mobile:"09121234567"});
 form.set("confirm","no");assert.equal(parseBrokerageStaffPreparationForm(form),null);
});
test("scoped preparation transport rejects unverified responses and foreign scope; only exact manager form is sent",async()=>{
 const context={enabled:true,authorization:"Bearer fixture.token",apiOrigin:new URL("https://api.example.test"),browserOrigin:"https://char-khoone.ir",configuredBrowserOrigin:"https://char-khoone.ir"};
 const item={id:agreementId,staffDisplayName:"مریم احمدی",mobileSuffix:"4567",state:"created",activationState:"not_started",membershipPrepared:false};
 const fixture={partnerId:own,page:1,hasMore:false,items:[item]};
 assert.deepEqual(parseBrokerageStaffPreparationPage(fixture,own,1),fixture);
 assert.equal(parseBrokerageStaffPreparationPage({...fixture,partnerId:foreign},own,1),null);
 assert.equal(parseBrokerageStaffPreparationPage({...fixture,items:[{...item,mobile:"09121234567"}]},own,1),null);
 assert.equal(parseBrokerageStaffPreparationPage({...fixture,items:[{...item,membershipPrepared:true}]},own,1),null);
 const input={requestId:agreementId,firstName:"مریم",lastName:"احمدی",username:"maryam.staff",mobile:"09121234567"};
 const action={type:"prepare",input};
 assert.equal(await requestBrokerageStaffPreparation({...context,browserOrigin:"https://foreign.test"},own,action,()=>assert.fail("foreign origin")),null);
 assert.deepEqual(await requestBrokerageStaffPreparation(context,own,action,async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/partners/brokerages/"+own+"/staff-provisioning/"+agreementId);
   assert.equal(init.method,"PUT");assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");
   assert.deepEqual(JSON.parse(init.body),{category:"brokerage-staff",partnerId:own,username:input.username,mobile:input.mobile,firstName:input.firstName,lastName:input.lastName});
   return new Response(JSON.stringify({id:agreementId,partnerId:own,state:"created"}),{status:201});
 }),{type:"prepare"});
 assert.equal(await requestBrokerageStaffPreparation(context,own,{type:"activate",requestId:agreementId},async()=>new Response(JSON.stringify({id:agreementId,partnerId:own,state:"created",activationState:"activated",mobileVerified:false,passwordConfirmed:true}))),null);
 assert.deepEqual(await requestBrokerageStaffPreparation(context,own,{type:"activate",requestId:agreementId},async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/partners/brokerages/"+own+"/staff-provisioning/"+agreementId+"/activate");assert.equal(init.method,"POST");assert.equal(init.body,undefined);
   return new Response(JSON.stringify({id:agreementId,partnerId:own,state:"created",activationState:"activated",mobileVerified:true,passwordConfirmed:true}));
 }),{type:"activate"});
 assert.deepEqual(await requestBrokerageStaffPreparation(context,own,{type:"prepare-membership",requestId:agreementId},async()=>new Response(null,{status:204})),{type:"prepare-membership"});
});

import {parseBrokerageEmployeePage,parseBrokerageEmployeeOverview} from "../src/lib/brokeragePortalData.ts";
test("employee workspace carries only exact own scope and local employee role, never manager data",()=>{
 const employee={brokerageId:own,name:"کارگزاری",role:"viewer"};
 assert.deepEqual(parseBrokerageEmployeePage({page:1,hasMore:false,items:[employee]},1),{page:1,hasMore:false,items:[employee]});
 assert.deepEqual(parseBrokerageEmployeeOverview(employee,own),employee);
 assert.equal(parseBrokerageEmployeeOverview(employee,foreign),null);
 assert.equal(parseBrokerageEmployeeOverview({...employee,role:"manager"},own),null);
 assert.equal(parseBrokerageEmployeeOverview({...employee,staffCount:7},own),null);
 assert.match(read("../src/app/partner/brokerage/[id]/page.tsx"),/employeeRole=\{employee.role\}/);
});

import {parseEmployeeAgreementGrants,requestEmployeeAgreementGrant} from "../src/lib/brokerageEmployeePermissions.ts";
test("employee agreement grant transport is scope-pinned, same-origin and contains no arbitrary permission payload",async()=>{
 const context={enabled:true,authorization:"Bearer fixture.token",apiOrigin:new URL("https://api.example.test"),browserOrigin:"https://char-khoone.ir",configuredBrowserOrigin:"https://char-khoone.ir"};
 const fixture={brokerageId:own,canGrant:true,eligibleUserIds:[agreementId],items:[{userId:agreementId,granted:true}]};
 assert.deepEqual(parseEmployeeAgreementGrants(fixture,own),fixture);
 assert.equal(parseEmployeeAgreementGrants({...fixture,brokerageId:foreign},own),null);
 assert.equal(parseEmployeeAgreementGrants({...fixture,eligibleUserIds:[]},own),null);
 assert.equal(await requestEmployeeAgreementGrant({...context,browserOrigin:"https://other.test"},own,{type:"grant",userId:agreementId},()=>assert.fail("cross-origin")),null);
 assert.deepEqual(await requestEmployeeAgreementGrant(context,own,{type:"grant",userId:agreementId},async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/brokerages/"+own+"/staff/"+agreementId+"/agreement-access");assert.equal(init.method,"PUT");assert.equal(init.body,undefined);
   return new Response(null,{status:204});
 }),{type:"grant"});
 assert.deepEqual(await requestEmployeeAgreementGrant(context,own,{type:"list"},async()=>new Response(JSON.stringify(fixture))),{type:"list",data:fixture});
 assert.deepEqual(parseBrokerageEmployeeOverview({brokerageId:own,name:"کارگزاری",role:"viewer",agreementReadAvailable:true},own),{brokerageId:own,name:"کارگزاری",role:"viewer",agreementReadAvailable:true});
});

import {parseEmployeeIssuerRoleStatus,requestEmployeeIssuerRole} from "../src/lib/brokerageEmployeePermissions.ts";
test("employee issuer role action sends only exact scoped employee ID and explicit confirmation path",async()=>{
 const context={enabled:true,authorization:"Bearer fixture.token",apiOrigin:new URL("https://api.example.test"),browserOrigin:"https://char-khoone.ir",configuredBrowserOrigin:"https://char-khoone.ir"};
 const fixture={brokerageId:own,items:[{userId:agreementId,state:"unknown"}]};
 assert.deepEqual(parseEmployeeIssuerRoleStatus(fixture,own),fixture);
 assert.equal(parseEmployeeIssuerRoleStatus({...fixture,items:[{userId:agreementId,state:"manager"}]},own),null);
 assert.equal(parseEmployeeIssuerRoleStatus({...fixture,items:[{userId:agreementId,state:"assigned",subject:"private"}]},own),null);
 assert.equal(await requestEmployeeIssuerRole({...context,browserOrigin:"https://other.test"},own,{type:"issue",userId:agreementId},()=>assert.fail("cross-origin")),null);
 assert.deepEqual(await requestEmployeeIssuerRole(context,own,{type:"issue",userId:agreementId},async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/brokerages/"+own+"/staff/"+agreementId+"/issuer-role");assert.equal(init.method,"POST");assert.equal(init.body,undefined);
   return new Response(null,{status:204});
 }),{type:"issue"});
});

// Execute the aggregate resources and realized profit parser/transport contract in the existing CI suite.
import "./brokerage-profit.test.mjs";

// Shared provider-confirmed payment history and workbook contracts.
import "./confirmed-payments.test.mjs";
