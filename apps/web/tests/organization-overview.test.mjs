import test from "node:test";
import assert from "node:assert/strict";
import {requestOrganizationOverview,requestAccessibleOrganizations} from "../src/lib/organizationOverview.ts";
const id="11111111-1111-4111-8111-111111111111", other="22222222-2222-4222-8222-222222222222";
const context={enabled:true,authorization:"Bearer test.token",base:"https://api.example.test",allowLocalHttp:false};
const plan={id:other,bankName:"بانک",title:"طرح",version:"v1",termMonths:12,interestTerms:"شرایط"};
const payload={organization:{id,name:"سازمان",partnerCode:3000001},plans:{items:[plan],page:1,pageSize:25,hasMore:false},casesAvailable:false};
const fixture=v=>async()=>new Response(JSON.stringify(v));
test("uses scope-pinned GET, bearer, no-store and no redirects",async()=>{
  assert.deepEqual(await requestOrganizationOverview(context,id,1,async(url,init)=>{
    assert.equal(url.href,"https://api.example.test/api/v1/partners/organizations/"+id+"/overview?page=1");
    assert.equal(init.headers.authorization,context.authorization);assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");
    return new Response(JSON.stringify(payload));
  }),payload);
});
test("closed for disabled, unauthenticated, off-origin or foreign data",async()=>{
  for(const c of [{...context,enabled:false},{...context,authorization:null},{...context,base:"https://api.example.test/else"},{...context,base:"http://internal"}])
    assert.equal(await requestOrganizationOverview(c,id,1,()=>assert.fail("not allowed")),null);
  for(const v of [{...payload,organization:{...payload.organization,id:other}},{...payload,casesAvailable:true},{...payload,plans:{...payload.plans,items:[plan,plan]}},{...payload,plans:{...payload.plans,page:2}}])
    assert.equal(await requestOrganizationOverview(context,id,1,fixture(v)),null);
  for(const status of [401,403,404,500]) assert.equal(await requestOrganizationOverview(context,id,1,async()=>new Response("{}",{status})),null);
});

test("selector returns only exact permitted organization; no fallback or private origin without reviewed ingress",async()=>{
 assert.deepEqual(await requestAccessibleOrganizations(context,fixture([{id,name:"سازمان",partnerCode:3000001}])),[{id,name:"سازمان",partnerCode:3000001}]);
 assert.equal(await requestAccessibleOrganizations(context,fixture([{id,name:"سازمان",partnerCode:3000001},{id:other,name:"دیگر",partnerCode:3000002}])),null);
 assert.equal(await requestAccessibleOrganizations({...context,base:"http://api:8080"},()=>assert.fail("not allowed")),null);
 assert.deepEqual(await requestAccessibleOrganizations({...context,base:"http://api:8080",allowPrivateApi:true},fixture([])),[]);
});

import {faDisplay,organizationManagerDisplayName,planVersionDisplay} from "../src/lib/organizationPresentation.ts";
test("organization display uses Persian digits without changing canonical identifiers",()=>{
 assert.equal(faDisplay("طرح 123 و ٤٥٦"),"طرح ۱۲۳ و ۴۵۶");
 assert.equal(planVersionDisplay("v12"),"۱۲");
 assert.equal(planVersionDisplay(id),"—");
 assert.equal(faDisplay("طرح "+id+" 12"),"طرح  ۱۲");
});
test("manager display name uses presentation claims only, never subject, email or username",()=>{
 const token=claims=>"Bearer e30."+Buffer.from(JSON.stringify(claims)).toString("base64url")+".signature";
 assert.equal(organizationManagerDisplayName(token({given_name:"مدیر",family_name:"نمونه",sub:id})),"مدیر نمونه");
 assert.equal(organizationManagerDisplayName(token({name:"مدیر نمونه 2"})),null);
 for(const c of [{sub:id,preferred_username:"staff",email:"staff@example.test"},{name:id},{name:"09123456789"},{name:"staff@example.test"},{name:"مریم 09123456789"},{name:"مریم "+id}])assert.equal(organizationManagerDisplayName(token(c)),null);
 assert.equal(organizationManagerDisplayName("Bearer invalid"),null);
});
