import test from "node:test";
import assert from "node:assert/strict";
import { parseAdminPanelAccess, mayEnterAdminRoute, staffPanelPaths } from "../src/lib/adminRoutePolicy.ts";

const directory = { canReadBanks: false, canReadOrganizations: false, canReadBrokerages: false };
const queues = { canReadCaseQueue: false, canReadPaymentQueue: false, canReadUserDirectory: false, canCreateUser: false, canReadCaseDetail: false };
const staff = (p = {}, o = {}) => parseAdminPanelAccess({ mode: "staff", permissions: { ...directory, ...p }, operations: { ...queues, ...o } });

test("no implicit staff access or malformed context", () => {
  for (const v of [null, {}, {mode:"staff"}, {mode:"staff",permissions:directory,operations:queues}, {mode:"staff",permissions:{...directory,canReadBanks:"true"},operations:queues}]) {
    const a = parseAdminPanelAccess(v);
    assert.deepEqual(a,{mode:"denied"});
    assert.equal(mayEnterAdminRoute(a,"/admin","GET"),false);
  }
});
test("queue grant opens only exact existing read route; never details or actions", () => {
  const a = staff({}, {canReadCaseQueue:true});
  assert.deepEqual(staffPanelPaths(a),["/admin","/admin/cases"]);
  assert.equal(mayEnterAdminRoute(a,"/admin/cases","GET"),true);
  assert.equal(mayEnterAdminRoute(a,"/admin/cases","HEAD"),true);
  for(const path of ["/admin/payments","/admin/cases/123","/admin/users","/admin/settings","/admin/partners","/admin/api/pilot/cases/123/reconcile","/admin/cases%2f123","/admin/cases/","/admin/cases-extra"])
    assert.equal(mayEnterAdminRoute(a,path,"GET"),false,path);
  for(const method of ["POST","PUT","PATCH","DELETE","OPTIONS"])
    assert.equal(mayEnterAdminRoute(a,"/admin/cases",method),false,method);
});
test("independent queue and directory grants, revocation and admin compatibility", () => {
  const a = staff({canReadBanks:true},{canReadPaymentQueue:true});
  assert.deepEqual(staffPanelPaths(a),["/admin","/admin/partners","/admin/payments"]);
  assert.equal(mayEnterAdminRoute(a,"/admin/payments/manual","GET"),false);
  assert.equal(mayEnterAdminRoute(a,"/admin/partners/people","GET"),false);
  assert.equal(mayEnterAdminRoute(staff({canReadBanks:true}),"/admin/payments","GET"),false);
  assert.equal(mayEnterAdminRoute(parseAdminPanelAccess({mode:"admin"}),"/admin/api/users","POST"),true);
  assert.equal(mayEnterAdminRoute({mode:"denied"},"/admin/login","GET"),true);
  assert.equal(mayEnterAdminRoute({mode:"denied"},"/admin/login/anything","GET"),false);
});

test("user directory read opens only the list, not account mutations or staff management", () => {
  const a = staff({}, {canReadUserDirectory:true});
  assert.deepEqual(staffPanelPaths(a), ["/admin","/admin/users"]);
  assert.equal(mayEnterAdminRoute(a,"/admin/users","GET"),true);
  for (const path of ["/admin/users/123","/admin/users/internal-staff","/admin/api/users","/admin/api/users/123/enabled"])
    assert.equal(mayEnterAdminRoute(a,path,"GET"),false);
  assert.equal(mayEnterAdminRoute(a,"/admin/users","POST"),false);
});

test("account create grant opens only explicit create form and action, not other mutations", () => {
  const a = staff({}, {canCreateUser:true});
  assert.deepEqual(staffPanelPaths(a), ["/admin","/admin/users"]);
  assert.equal(mayEnterAdminRoute(a,"/admin/api/users","POST"),true);
  assert.equal(mayEnterAdminRoute(a,"/admin/api/users/123/enabled","POST"),false);
  assert.equal(mayEnterAdminRoute(a,"/admin/users/internal-staff","GET"),false);
  assert.equal(mayEnterAdminRoute(staff({}, {canReadUserDirectory:true}),"/admin/api/users","POST"),false);
});

test("case detail grant is separate from case queue and never opens reconciliation", () => {
  const id = "a136c6d2-667f-4b13-9864-b64f8b595f01";
  const path = "/admin/cases/" + id;
  const a = staff({}, {canReadCaseDetail:true});
  assert.equal(mayEnterAdminRoute(a,path,"GET"),true);
  assert.equal(mayEnterAdminRoute(a,path,"POST"),false);
  assert.equal(mayEnterAdminRoute(a,path+"/other","GET"),false);
  assert.equal(mayEnterAdminRoute(a,"/admin/cases","GET"),false);
  assert.equal(mayEnterAdminRoute(a,"/admin/api/pilot/cases/"+id+"/reconcile","POST"),false);
  assert.equal(mayEnterAdminRoute(staff({}, {canReadCaseQueue:true}),path,"GET"),false);
});
