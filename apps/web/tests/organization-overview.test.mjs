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

import {readBeneficiaryExport,readBeneficiaryRoster,mutateBeneficiaryRoster,parseBeneficiaryForm,normalizeNationalId} from "../src/lib/organizationBeneficiaryRoster.ts";
test("beneficiary roster is exact organization, masked-only and disabled without explicit gate", async()=>{
 const prior=process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED;
 const data={organizationId:id,page:1,pageSize:25,hasMore:false,canAdd:true,items:[{id:other,maskedNationalId:"••••••4561",maskedMobile:"•••••••4567",addedAtUtc:"2026-12-27T00:00:00Z"}]};
 try{
  delete process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED;
  assert.equal(await readBeneficiaryRoster(context,id,1,()=>assert.fail("feature off")),null);
  process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED="true";
  assert.deepEqual(await readBeneficiaryRoster(context,id,1,async(url,init)=>{
   assert.equal(url.href,"https://api.example.test/api/v1/partners/organizations/"+id+"/beneficiaries?page=1");
   assert.equal(init.headers.authorization,context.authorization);assert.equal(init.cache,"no-store");assert.equal(init.redirect,"error");
   return new Response(JSON.stringify(data));
  }),data);
  for(const payload of [{...data,organizationId:other},{...data,items:[{...data.items[0],maskedNationalId:"0071234561"}]},{...data,items:[data.items[0],data.items[0]]}])
   assert.equal(await readBeneficiaryRoster(context,id,1,fixture(payload)),null);
  assert.equal(await mutateBeneficiaryRoster(context,id,{action:"add",nationalId:"0071234561",firstName:"مریم",lastName:"احمدی",mobile:"09121234567"},async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/partners/organizations/"+id+"/beneficiaries");
   assert.equal(init.method,"POST");assert.equal(init.cache,"no-store");assert.deepEqual(JSON.parse(init.body),{nationalId:"0071234561",firstName:"مریم",lastName:"احمدی",mobile:"09121234567",confirm:true});
   return new Response(null,{status:204});
  }),true);
  assert.equal(await mutateBeneficiaryRoster(context,id,{action:"complete",memberId:other,nationalId:"0071234561",firstName:"مریم",lastName:"احمدی",mobile:"09121234567"},async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/partners/organizations/"+id+"/beneficiaries/"+other+"/complete");assert.equal(init.method,"POST");assert.equal(init.cache,"no-store");
   assert.deepEqual(JSON.parse(init.body),{nationalId:"0071234561",firstName:"مریم",lastName:"احمدی",mobile:"09121234567",confirm:true});return new Response(null,{status:204});
  }),true);
  assert.equal(await mutateBeneficiaryRoster(context,id,{action:"revoke",memberId:other},async(url,init)=>{
   assert.equal(url.pathname,"/api/v1/partners/organizations/"+id+"/beneficiaries/"+other+"/revoke");
   assert.equal(init.body,undefined);return new Response(null,{status:204});
  }),true);
 }finally{if(prior===undefined)delete process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED;else process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED=prior;}
});
test("beneficiary forms require explicit confirmation and normalized valid national ID, no injected fields",()=>{
 assert.equal(normalizeNationalId("۰۰۷۱۲۳۴۵۶۱"),"0071234561");
 assert.equal(normalizeNationalId("۰۰۰۰۰۰۰۰۰۰"),null);
 const form=new FormData();form.set("action","add");form.set("nationalId","۰۰۷۱۲۳۴۵۶۱");form.set("confirm","true");form.set("firstName","مریم");form.set("lastName","احمدی");form.set("mobile","۰۹۱۲۱۲۳۴۵۶۷");
 assert.deepEqual(parseBeneficiaryForm(form),{action:"add",nationalId:"0071234561",firstName:"مریم",lastName:"احمدی",mobile:"09121234567"});
 form.delete("mobile");assert.equal(parseBeneficiaryForm(form),null);form.set("mobile","09121234567");form.append("organizationId",other);assert.equal(parseBeneficiaryForm(form),null);form.delete("organizationId");form.append("nationalId","0071234561");assert.equal(parseBeneficiaryForm(form),null);
});

test("roster export rejects foreign scope and unexpected private values, and preserves masked-only snapshot",async()=>{
 const prior=process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED;
 try{
  process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED="true";
  const row={maskedNationalId:"••••••4561",maskedMobile:"•••••••4567",firstName:"مریم",lastName:"احمدی",addedAtUtc:"2026-12-27T00:00:00Z"};
  const value={organizationId:id,items:[row]};
  assert.deepEqual(await readBeneficiaryExport(context,id,async(url,init)=>{assert.equal(url.pathname,"/api/v1/partners/organizations/"+id+"/beneficiaries/export");assert.equal(init.cache,"no-store");return new Response(JSON.stringify(value));}),{items:[row]});
  for(const payload of [{...value,organizationId:other},{...value,items:[{...row,maskedMobile:"09121234567"}]},{...value,items:[{...row,mobile:"09121234567"}]}])
    assert.equal(await readBeneficiaryExport(context,id,fixture(payload)),null);
  assert.deepEqual(await readBeneficiaryExport(context,id,async()=>new Response(null,{status:409})),{tooLarge:true});
 }finally{if(prior===undefined)delete process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED;else process.env.CHARKHOONE_ORGANIZATION_BENEFICIARY_WEB_ENABLED=prior;}
});
