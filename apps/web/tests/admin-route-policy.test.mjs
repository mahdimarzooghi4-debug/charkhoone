import test from "node:test";
import assert from "node:assert/strict";
import { directoryUserName } from "../src/lib/adminDirectoryName.ts";
import { parseAdminPanelAccess, mayEnterAdminRoute, staffPanelPaths, mayShowNativeAdminLogout } from "../src/lib/adminRoutePolicy.ts";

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
  assert.equal(mayEnterAdminRoute(parseAdminPanelAccess({mode:"admin"}),"/admin/api/users","POST"),false);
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

test("legacy account create grant cannot open unscoped provisioning", () => {
  const a = staff({}, {canCreateUser:true});
  assert.deepEqual(a, {mode:"denied"});
  assert.deepEqual(staffPanelPaths(a), []);
  assert.equal(mayEnterAdminRoute(a,"/admin/api/users","POST"),false);
  const reader = staff({}, {canCreateUser:true,canReadUserDirectory:true});
  assert.equal(reader.operations.canCreateUser,false);
  assert.deepEqual(staffPanelPaths(reader), ["/admin","/admin/users"]);
  assert.equal(mayEnterAdminRoute(reader,"/admin/api/users","POST"),false);
  assert.equal(mayEnterAdminRoute(reader,"/admin/api/users/123/enabled","POST"),false);
  assert.equal(mayEnterAdminRoute(reader,"/admin/users/internal-staff","GET"),false);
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

test("Figma dashboard keeps unavailable data explicit and does not restore sample financial claims", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = await readFile(new URL("../src/app/admin/page.tsx", import.meta.url), "utf8");
  for (const title of ["کاربران ثبت‌شده", "پرونده‌های در جریان", "تراکنش‌های امروز", "در انتظار تسویه شرکا", "نیازمند اقدام", "وضعیت مالی و قراردادی شرکا", "عملکرد مالی امروز", "سلامت سرویس‌ها", "آخرین فعالیت‌ها"]) {
    assert.ok(source.includes(title), title);
  }
  assert.ok(source.includes("dashboardCount(data?.openCases)"));
  assert.ok(source.includes("readAdminDashboard()"));
  assert.ok(!source.includes('const unavailable = "—"'));
  for (const fixture of ["۱۲٬۸۴۰", "۴۲۳ پرونده", "۱۸۶ تراکنش", "۱.۸ میلیارد", "API-BANK-02", "STL-1405-431"]) {
    assert.ok(!source.includes(fixture), fixture);
  }
  assert.ok(source.includes('href="/admin/payments/manual"'));
  assert.ok(source.includes('/admin/partners#register-partner'));
  assert.ok(source.includes('href="/admin/payments?status=ReconciliationRequired"'));
  assert.ok(source.includes('partnerRegistrationEnabled()'));
  assert.ok(source.indexOf('if (access.mode === "denied")') < source.indexOf('data-node-id="675:43"'));
  assert.ok(source.indexOf('if (access.mode === "staff")') < source.indexOf('data-node-id="675:43"'));
});

test("case queue filters cover the actual domain workflow and preserve enum keys", async () => {
  const { caseStatusFilters, caseStatusLabels, formatCaseStatus, caseStatusTone, formatCaseOperation } = await import("../src/lib/adminCaseLabels.ts");
  const expected = ["Draft","IdentityPending","OrganizationCheckPending","PlanSelectionPending","PropertyContractPending","ExternalChecksPending","ExternalCheckIndeterminate","NeedsDocuments","DecisionReady","BankApprovalPending","FundingPending","ApprovedFunded","Rejected","Withdrawn","Expired"];
  assert.deepEqual(caseStatusFilters.map(item => item.value), ["", ...expected]);
  assert.deepEqual(Object.keys(caseStatusLabels), expected);
  for (const key of expected) assert.ok(/[\u0600-\u06ff]/.test(formatCaseStatus(key)));
  assert.equal(caseStatusTone("ApprovedFunded"), "success");
  assert.equal(caseStatusTone("Rejected"), "danger");
  assert.equal(caseStatusTone("ExternalCheckIndeterminate"), "warning");
  assert.equal(caseStatusTone("Inactive"), "neutral");
  assert.equal(formatCaseStatus("unrecognized"), "وضعیت نامشخص");
  assert.equal(formatCaseOperation("BankFunding"), "تأمین مالی بانکی");
});

test("payment filters preserve all authoritative status keys and do not mark reversals successful", async () => {
  const { paymentStatusFilters, formatPaymentStatus, formatPaymentKind, paymentStatusTone } = await import("../src/lib/adminPaymentLabels.ts");
  assert.deepEqual(paymentStatusFilters.map(item => item.value), ["","Created","Pending","Unknown","ReconciliationRequired","Succeeded","Failed","ArrearsBlocked","Reversed"]);
  assert.equal(formatPaymentStatus("ReconciliationRequired"), "نیازمند تطبیق");
  assert.equal(formatPaymentKind("OwnerPayment"), "پرداخت به مالک");
  assert.equal(formatPaymentKind("BankInterest"), "سود بانکی");
  assert.equal(paymentStatusTone("Succeeded"), "success");
  assert.equal(paymentStatusTone("Reversed"), "neutral");
  assert.equal(paymentStatusTone("ArrearsBlocked"), "danger");
  assert.equal(paymentStatusTone("NotSucceeded"), "neutral");
});
test("payment detail fixture is never rendered in the live admin panel", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = await readFile(new URL("../src/app/admin/payments/[id]/page.tsx", import.meta.url), "utf8");
  assert.ok(source.indexOf("if (!isAdminPreviewMode())") < source.indexOf("const item = payments[id]"));
  assert.ok(source.includes('mode !== "admin"'));
  const css = await readFile(new URL("../src/app/admin/payments/payments.css", import.meta.url), "utf8");
  assert.match(css, /\.admin-payments__filters\s*\{\s*direction: rtl;\s*justify-content: flex-start;\s*flex-wrap: wrap;/);
});

test("real partner management routes do not show historical preview fixtures", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = await readFile(new URL("../src/app/admin/partners/[id]/page.tsx", import.meta.url), "utf8");
  assert.ok(source.indexOf("if (!isAdminPreviewMode())") < source.indexOf("const partner = partners[id]"));
  const newPage = await readFile(new URL("../src/app/admin/partners/new/page.tsx", import.meta.url), "utf8");
  assert.ok(newPage.includes('redirect("/admin/partners#register-partner")'));
  const overlay = await readFile(new URL("../../../deploy/compose.central-partner-management.yaml", import.meta.url), "utf8");
  assert.ok(overlay.includes("CentralPartnerDirectory__BanksEnabled"));
  assert.ok(overlay.includes("CentralBrokerageRegistry__Enabled"));
  for (const key of ["InitialActivationEnabled","DelegatedStaffRuntimeEnabled","CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED"]) assert.ok(!overlay.includes(key));
  for (const line of overlay.split("\n").filter(l => l.includes("Enabled:") || l.includes("_ENABLED:"))) assert.ok(line.includes(":-false}"), line);
});

test("general settings do not report fixture service status or support contacts as live", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = await readFile(new URL("../src/app/admin/settings/page.tsx", import.meta.url), "utf8");
  assert.ok(source.includes('previewMode ? item.value : liveMetrics?.[index] ?? unavailable'));
  assert.ok(source.includes('previewMode ? item.status : "نامشخص"'));
  assert.ok(source.includes('previewMode ? "support@charkhooneh.ir" : ""'));
  assert.ok(source.includes('previewMode ? "مجاز" : unavailable'));
  const tabs = await readFile(new URL("../src/app/admin/settings/SettingsTabs.tsx", import.meta.url), "utf8");
  assert.ok(tabs.includes('dir="rtl"'));
  assert.ok(tabs.includes('aria-current={href === currentPath'));
  for (const part of ["calculator","website","sms","integrations","financial-products","membership-plans"]) {
    const page = await readFile(new URL("../src/app/admin/settings/" + part + "/page.tsx", import.meta.url), "utf8");
    assert.ok(page.includes('SettingsTabs activePath="/admin/settings/' + part + '"'));
    assert.ok(page.includes("مقادیر، وضعیت‌ها و رویدادهای این بخش نمونه‌اند"));
  }
});

test("self identity activation is explicit, default-off, and cannot select another account", async () => {
  const { selfIdentityActivationEnabled, selfIdentityOrigin, validSelfIdentityConfirmation } = await import("../src/lib/adminSelfIdentity.ts");
  const env = { CHARKHOONE_ADMIN_SELF_IDENTITY_ACTIVATION_ENABLED: "true" };
  assert.equal(selfIdentityActivationEnabled({}), false);
  assert.equal(selfIdentityActivationEnabled(env), true);
  assert.equal(selfIdentityActivationEnabled({...env, CHARKHOONE_ADMIN_PREVIEW_MODE:"true"}), false);
  assert.equal(selfIdentityActivationEnabled({...env, CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED:"true"}), false);
  assert.ok(selfIdentityOrigin("https://char-khoone.ir", "https://char-khoone.ir"));
  for (const bad of [null, "https://other.invalid", "http://char-khoone.ir"]) assert.equal(selfIdentityOrigin("https://char-khoone.ir", bad), null);
  const form = new FormData();
  assert.equal(validSelfIdentityConfirmation(form), false);
  form.append("confirm", "self");
  assert.equal(validSelfIdentityConfirmation(form), true);
  form.append("subject","another-account");
  assert.equal(validSelfIdentityConfirmation(form), false);
  const duplicate = new FormData();
  duplicate.append("confirm","self");
  duplicate.append("confirm","self");
  assert.equal(validSelfIdentityConfirmation(duplicate), false);
  const { readFile } = await import("node:fs/promises");
  const route = await readFile(new URL("../src/app/admin/api/users/self-identity/route.ts", import.meta.url), "utf8");
  assert.ok(route.includes('pilotApiRequest<void>("/api/v1/mobile/account/activate", {method:"POST"})'));
  assert.ok(!route.includes("form.get("));
});


test("provisioned account handoff requires current enabled identity and exact category and partner", async () => {
  const { scopedAppointmentTarget } = await import("../src/lib/adminProvisioningScope.ts");
  const subject = "a136c6d2-667f-4b13-9864-b64f8b595f01";
  const user = "b136c6d2-667f-4b13-9864-b64f8b595f02";
  const partner = "c136c6d2-667f-4b13-9864-b64f8b595f03";
  const other = "d136c6d2-667f-4b13-9864-b64f8b595f04";
  for (const [category, kind, partnerId] of [["internal-staff","internal",null],["bank-manager","banks",partner],
      ["organization-manager","organizations",partner],["brokerage-manager","brokerages",partner]]) {
    const row = {category,partnerId,state:"created",activationState:"activated",accountState:"enabled",subject,internalUserId:user};
    assert.equal(scopedAppointmentTarget(row,kind,partnerId??""),user);
    for(const wrong of ["internal","banks","organizations","brokerages"].filter(x=>x!==kind))
      assert.equal(scopedAppointmentTarget(row,wrong,partnerId??""),undefined);
    assert.equal(scopedAppointmentTarget(row,kind,other),undefined);
    for(const change of [{state:"unknown"},{activationState:"pending"},{activationState:"unknown"},
      {accountState:"disabled"},{accountState:"unavailable"},{internalUserId:null},{subject:null},{category:"owner"}])
      assert.equal(scopedAppointmentTarget({...row,...change},kind,partnerId??""),undefined);
  }
  const access = staff({}, {canReadUserDirectory:true});
  assert.equal(mayEnterAdminRoute(access,"/admin/api/users/provisioning","POST"),false);
  assert.equal(mayEnterAdminRoute(access,"/admin/users/internal-staff","GET"),false);
});


test("dashboard distinguishes empty authoritative data from unavailable data and preserves exact monetary text", async () => {
  const { dashboardCount, dashboardRial } = await import("../src/lib/adminDashboardValues.ts");
  assert.equal(dashboardCount(0), "۰");
  assert.equal(dashboardCount(1250), "۱٬۲۵۰");
  for (const invalid of [undefined, null, NaN, -1, "0", 1.25, Infinity])
    assert.equal(dashboardCount(invalid), "نامشخص");
  assert.equal(dashboardRial("0"), "۰ ریال");
  assert.equal(dashboardRial("9007199254740993.125"), "۹٬۰۰۷٬۱۹۹٬۲۵۴٬۷۴۰٬۹۹۳٫۱۲۵ ریال");
  assert.equal(dashboardRial(null), "نامشخص");
});


test("manual evidence form enters only a pending-evidence API, never a successful payment", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = await readFile(new URL("../src/app/admin/payments/manual/page.tsx", import.meta.url), "utf8");
  const route = await readFile(new URL("../src/app/admin/api/pilot/manual-payments/route.ts", import.meta.url), "utf8");
  assert.ok(source.includes('action="/admin/api/pilot/manual-payments"'));
  assert.ok(source.includes('name="receipt"'));
  assert.ok(source.includes("در انتظار بررسی و تأیید مالی"));
  assert.ok(!source.includes('name="status"'));
  assert.ok(route.includes('request.headers.get("origin") !== origin.origin'));
  assert.ok(route.includes('"/api/v1/pilot/manual-payments"'));
  assert.ok(!route.includes('status:"Succeeded"'));
  assert.equal(mayEnterAdminRoute(staff({}, {canReadPaymentQueue:true}),"/admin/api/pilot/manual-payments","POST"),false);
});

test("central user management follows the scoped onboarding contract and hides protected mutations", async () => {
  const { readFile } = await import("node:fs/promises");
  const directory = await readFile(new URL("../src/app/admin/users/page.tsx", import.meta.url), "utf8");
  const provisioning = await readFile(new URL("../src/app/admin/users/AccountProvisioning.tsx", import.meta.url), "utf8");
  assert.ok(directory.includes("/api/v1/admin/users/directory"));
  assert.ok(directory.includes("/api/v1/internal-staff/operations/users"));
  assert.ok(directory.includes('user.enabledAction === "enable" || user.enabledAction === "disable"'));
  assert.ok(directory.includes('user.enabledAction === "onboarding"'));
  assert.ok(directory.includes("user.isCurrent"));
  assert.ok(provisioning.includes("listProvisioning(page)"));
  assert.ok(provisioning.includes('record?.activationAvailable === true'));
  assert.ok(provisioning.includes('record?.bindingAvailable === true'));
  assert.ok(!provisioning.includes('name="password"'));
  assert.ok(!provisioning.includes('name="otp"'));
  assert.equal(mayEnterAdminRoute(staff({}, {canReadUserDirectory:true}),"/admin/api/users/provisioning","POST"),false);
});

test("live payment detail, settlement and reconciliation surfaces never render financial fixtures", async () => {
  const {readFile}=await import("node:fs/promises");
  const read=(name)=>readFile(new URL("../src/app/admin/"+name,import.meta.url),"utf8");
  const detail=await read("payments/[id]/page.tsx"), settlements=await read("payments/settlements/page.tsx"), reconciliation=await read("payments/reconciliation/page.tsx");
  assert.ok(detail.includes("await getPilotPayment(id)"));
  assert.ok(settlements.includes("await getPilotSettlements(kind,page)"));
  assert.ok(reconciliation.includes("getPilotPayments(page,50,status)"));
  assert.ok(reconciliation.includes("listManualEvidence(manualPage)"));
  for (const page of [settlements,reconciliation]) {
    assert.ok(!page.includes("usePreviewRows"));
    assert.ok(!page.includes("method=\"post\""));
    assert.ok(!page.includes("action=\""));
  }
  for(const name of ["payments/page.tsx","cases/page.tsx"]) assert.ok((await read(name)).includes("response.hasMore === true"));
  const staffAccess=staff({}, {canReadPaymentQueue:true});
  for(const path of ["/admin/payments/settlements","/admin/payments/reconciliation","/admin/payments/manual","/admin/payments/123"])
    assert.equal(mayEnterAdminRoute(staffAccess,path,"GET"),false);
});

test("partner registration asks only for name and presents allocated codes rather than UUIDs", async () => {
  const {readFile}=await import("node:fs/promises");
  const page=await readFile(new URL("../src/app/admin/partners/page.tsx",import.meta.url),"utf8");
  const route=await readFile(new URL("../src/app/admin/api/partners/register/route.ts",import.meta.url),"utf8");
  const lib=await readFile(new URL("../src/lib/adminPartnerDirectory.ts",import.meta.url),"utf8");
  assert.ok(page.includes('type="hidden" name="id"'));
  assert.ok(!page.includes('name="bankId"'));
  assert.ok(page.includes("formatPartnerCode(item.partnerCode, kind)"));
  assert.ok(!page.includes('>{item.id}</bdi>'));
  assert.ok(route.includes('new Set(["kind", "id", "name"])'));
  assert.ok(lib.includes('JSON.stringify({ name })'));
});

test("settings tabs, live read-only actions and all preview detail guards", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = path => readFile(new URL("../src/app/admin/settings/" + path, import.meta.url), "utf8");
  const general = await source("page.tsx");
  assert.ok(general.includes("await readSettingsHealth()"));
  assert.ok(general.includes('<form action="/admin/settings" method="get">'));
  assert.ok(general.includes('type="button" disabled>ذخیره اطلاعات'));
  const calc = await source("calculator/page.tsx");
  assert.ok(calc.includes('if (!isAdminPreviewMode()) return <LiveCalculator'));
  assert.ok(calc.includes('await testSettingsCalculator(cash,rent)'));
  assert.ok(calc.includes('method="get" action="/admin/settings/calculator"'));
  const finance = await source("financial-products/page.tsx");
  assert.ok(finance.includes('if (!isAdminPreviewMode()) return <LiveFinancialProducts'));
  assert.ok(finance.includes('readSettingsPlans(page)'));
  for (const route of [
    "calculator/rules/[id]/page.tsx","website/sections/[id]/page.tsx","sms/templates/[id]/page.tsx","integrations/[id]/page.tsx",
    "financial-products/new/page.tsx","financial-products/[id]/page.tsx","membership-plans/new/page.tsx","membership-plans/[id]/page.tsx"]) {
    assert.ok((await source(route)).includes("if (!isAdminPreviewMode()) return <UnavailableSettings"),route);
  }
  assert.ok((await source("layout.tsx")).includes('readAdminPanelAccess()).mode !== "admin"'));
});

test("catalog mutations use exact origin, real admin endpoints and draft review", async () => {
  const {readFile}=await import("node:fs/promises");
  const read=p=>readFile(new URL("../src/"+p,import.meta.url),"utf8");
  const finance=await read("app/admin/settings/financial-products/page.tsx");
  const members=await read("app/admin/settings/membership-plans/page.tsx");
  const mutation=await read("app/admin/api/catalog/route.ts");
  assert.ok(finance.includes("await readFinancialDraft(query.review)"));
  assert.ok(finance.includes('name="approvalReference"'));
  assert.ok(finance.includes('name="expectedTerms"'));
  assert.ok(members.includes("await readMembershipPlans(page)"));
  assert.ok(members.includes('name="revision"'));
  assert.ok(mutation.includes('request.headers.get("origin")!==origin.origin'));
  assert.ok(mutation.includes('if(isAdminPreviewMode())'));
  assert.ok(mutation.includes('pilotApiRequest('));
});

test("operational general, site and SMS surfaces separate real controls from providers",async()=>{
  const {readFile}=await import("node:fs/promises");
  const source=p=>readFile(new URL("../src/"+p,import.meta.url),"utf8");
  const general=await source("app/admin/settings/page.tsx");
  const website=await source("app/admin/settings/website/page.tsx");
  const sms=await source("app/admin/settings/sms/page.tsx");
  const integrations=await source("app/admin/settings/integrations/page.tsx");
  assert.ok(general.includes("await readGeneralSettings()"));
  assert.ok(general.includes('name="acceptNewCases"'));
  assert.ok(website.includes("await readWebsiteSettings()"));
  assert.ok(website.includes('name="draftRevision"'));
  assert.ok(sms.includes("await readSmsConfiguration()"));
  assert.ok(integrations.includes("readSettingsHealth()"));
  const proxy=await source("app/admin/api/settings/route.ts");
  assert.ok(proxy.includes('request.headers.get("origin")!==origin.origin'));
});


test("admin sample-data banner is gated by explicit preview mode", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = await readFile(new URL("../src/components/admin/AdminShell.tsx", import.meta.url), "utf8");
  assert.match(source, /accessMode === "admin" && previewMode && !isOperationalRoute && <p className="admin-shell__preview-note"/);
  assert.equal((source.match(/className="admin-shell__preview-note"/g) ?? []).length, 1);
});


test("SMS is no longer a settings navigation tab and integration health remains", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = p => readFile(new URL("../src/app/admin/settings/" + p, import.meta.url), "utf8");
  for (const p of ["SettingsTabs.tsx","website/sections/[id]/page.tsx","calculator/rules/[id]/page.tsx","integrations/[id]/page.tsx","financial-products/new/page.tsx","financial-products/[id]/page.tsx","membership-plans/new/page.tsx","membership-plans/[id]/page.tsx","sms/templates/[id]/page.tsx"]) {
    assert.doesNotMatch(await source(p), /\["پیامک",\s*"\/admin\/settings\/sms"\]/, p);
  }
  assert.match(await source("integrations/page.tsx"), /readSmsConfiguration\(\)/);
  assert.match(await source("settings.css"), /admin-settings__tabs\{display:grid;grid-template-columns:repeat\(6,/);
});


test("manual payment uses real destination and issuing bank selection without changing evidence semantics", async () => {
  const { readFile } = await import("node:fs/promises");
  const page = await readFile(new URL("../src/app/admin/payments/manual/page.tsx", import.meta.url), "utf8");
  assert.match(page, /getPilotCases\(page, 25\)/);
  assert.match(page, /listPartners\(kind,page\)/);
  assert.match(page, /<SearchableChoice name="targetId"/);
  assert.match(page, /<SearchableChoice name="issuerBankId"/);
  assert.doesNotMatch(page, /<input name="(?:targetId|issuerBankId)"/);
  assert.match(page, /disabled=\{!hasSelection\}/);
  assert.match(page, /در انتظار بررسی و تأیید مالی/);
  assert.match(page, /<input type="hidden" name="paymentType" value="partner"/);
});


test("revenue and contract administration stay restricted to platform administrators",()=>{
 const reader=staff({canReadBanks:true,canReadBrokerages:true},{canReadPaymentQueue:true});
 for(const path of ["/admin/payments/revenue","/admin/partners/revenue-agreements","/admin/api/partners/revenue-agreements"]){
   for(const method of ["GET","POST"])assert.equal(mayEnterAdminRoute(reader,path,method),false);
 }
 assert.equal(mayEnterAdminRoute({mode:"admin"},"/admin/partners/revenue-agreements","GET"),true);
 assert.equal(mayEnterAdminRoute({mode:"admin"},"/admin/api/partners/revenue-agreements","POST"),true);
});

test("revenue is independent, admin-only, and preserves negative amounts exactly", async () => {
  const { readFile } = await import("node:fs/promises");
  const { signedRevenueRial } = await import("../src/lib/adminDashboardValues.ts");
  assert.equal(signedRevenueRial("-9007199254740993"),"−۹٬۰۰۷٬۱۹۹٬۲۵۴٬۷۴۰٬۹۹۳ ریال");
  assert.equal(signedRevenueRial("0"),"۰ ریال");
  assert.equal(signedRevenueRial("bad"),"نامشخص");
  const a=staff({}, {canReadPaymentQueue:true});
  assert.equal(mayEnterAdminRoute(a,"/admin/revenue","GET"),false);
  assert.equal(mayEnterAdminRoute(a,"/admin/payments/revenue","GET"),false);
  assert.equal(mayEnterAdminRoute({mode:"admin"},"/admin/revenue","GET"),true);
  const sidebar=await readFile(new URL("../src/components/admin/AdminSidebar.tsx",import.meta.url),"utf8");
  assert.ok(sidebar.includes('href: "/admin/revenue"'));
  const page=await readFile(new URL("../src/app/admin/revenue/page.tsx",import.meta.url),"utf8");
  assert.ok(page.includes('access.mode!=="admin"'));
  assert.ok(page.includes("signedRevenueRial(item.amountRial)"));
  const old=await readFile(new URL("../src/app/admin/payments/revenue/page.tsx",import.meta.url),"utf8");
  assert.ok(old.includes('redirect("/admin/revenue"'));
});

test("admin navigation retains six shared settings tabs and a separate income tab", async () => {
  const { readFile } = await import("node:fs/promises");
  const source = p => readFile(new URL("../src/" + p, import.meta.url), "utf8");
  const sidebar = await source("components/admin/AdminSidebar.tsx");
  assert.match(sidebar, /href: "\/admin\/revenue", label: "درآمدها"/);
  assert.match(sidebar, /staffPaths\.includes\(item\.href\)/);
  const tabs = await source("app/admin/settings/SettingsTabs.tsx");
  assert.equal((tabs.match(/\["[^"]+", "\/admin\/settings(?:\/[^"]*)?"\]/g)??[]).length,6);
  assert.match(tabs, /aria-current=/);
  for(const path of ["calculator/rules/[id]","financial-products/[id]","financial-products/new","integrations/[id]","membership-plans/[id]","membership-plans/new","sms/templates/[id]","website/sections/[id]"]){
    const page=await source("app/admin/settings/"+path+"/page.tsx");
    assert.match(page, /<SettingsTabs activePath=/,path);
    assert.doesNotMatch(page, /const tabs =/,path);
  }
  const revenue=await source("app/admin/revenue/page.tsx");
  assert.ok(revenue.includes('href="/admin/partners?kind=banks"'));
  assert.ok(revenue.includes('href="/admin/partners?kind=brokerages"'));
  assert.ok(revenue.includes("href={url(1,code)}"));
  assert.ok(revenue.includes("خالص درآمد همه منابع"));
});

test("Persian calendar converts valid dates and rejects invalid leap days",async()=>{
 const {persianToIso,persianMonthDays}=await import("../src/lib/persianCalendar.ts");
 assert.equal(persianToIso(1405,1,1),"2026-03-21");
 assert.equal(persianToIso(1405,9,28),"2026-12-19");
 assert.equal(persianToIso(1403,12,30),"2025-03-20");
 assert.equal(persianToIso(1404,12,30),"");
 assert.equal(persianToIso(1405,7,31),"");
 assert.equal(persianToIso(1405,0,1),"");
 assert.equal(persianMonthDays(1403,12),30);
 assert.equal(persianMonthDays(1404,12),29);
});

test("partner deletion is admin only and the confirmation uses a real POST endpoint",async()=>{
 const {readFile}=await import("node:fs/promises");
 const read=p=>readFile(new URL("../src/"+p,import.meta.url),"utf8");
 const route=await read("app/admin/api/partners/delete/route.ts");
 const button=await read("app/admin/partners/DeletePartnerButton.tsx");
 assert.match(route,/readAdminPanelAccess/);
 assert.match(route,/request.headers.get\("origin"\) !== origin.origin/);
 assert.match(route,/method:"DELETE"/);
 assert.match(button,/window.confirm/);
 assert.match(button,/action="\/admin\/api\/partners\/delete"/);
 assert.equal(mayEnterAdminRoute(staff({canReadBanks:true},{}),"/admin/api/partners/delete","POST"),false);
});

test("operations dashboard uses readable labels and never guesses unfamiliar audit states", async () => {
  const { activityActionLabel, activitySectionLabel } = await import("../src/lib/adminActivityLabels.ts");
  const { formatPaymentKind, formatPaymentStatus } = await import("../src/lib/adminPaymentLabels.ts");
  const { formatCaseOperation } = await import("../src/lib/adminCaseLabels.ts");
  assert.equal(activityActionLabel("manual_payment_evidence_recorded"), "ثبت مستند پرداخت دستی");
  assert.equal(activityActionLabel("unexpected_internal_code"), "رویداد نیازمند بررسی");
  assert.equal(activitySectionLabel("PaymentInstruction"), "پرداخت");
  assert.equal(activitySectionLabel("unexpected_internal_type"), "بخش نامشخص");
  assert.equal(formatPaymentKind("unknown_kind"), "نوع نامشخص");
  assert.equal(formatPaymentStatus("unknown_state"), "وضعیت نامشخص");
  assert.equal(formatCaseOperation("unknown_operation"), "اقدام نامشخص");
});

test("customer status and error displays do not echo internal diagnostics", async () => {
  const { applicationStatusLabel } = await import("../src/lib/contractRegistrationData.ts");
  const { obligationLabel } = await import("../src/lib/monthlyProgressData.ts");
  assert.equal(applicationStatusLabel("internal_state_code"), "وضعیت نامشخص");
  assert.equal(obligationLabel("internal_state_code"), "وضعیت نامشخص");
  const { readFile } = await import("node:fs/promises");
  const login = await readFile(new URL("../src/app/admin/login/AdminLoginView.tsx", import.meta.url), "utf8");
  assert.doesNotMatch(login, /backend فقط|reverse proxy|Authorization: Bearer|مرز امنیتی|allowlist PilotOperations/);
  const errors = await Promise.all(["admin/cases/page.tsx","admin/cases/[id]/page.tsx","admin/payments/page.tsx","admin/users/page.tsx"].map(path => readFile(new URL("../src/app/"+path, import.meta.url), "utf8")));
  errors.forEach(source => assert.doesNotMatch(source, /کد:.*HTTP|pilot_web_unexpected_error|pilot_payment_web_unexpected_error/));
});

test("central directory shows genuine profile name only when issuer name is absent", () => {
  assert.deepEqual(directoryUserName(null, null, "نام حساب من"), {text:"نام حساب من", fromProfile:true});
  assert.deepEqual(directoryUserName("نام هویتی", null, "نام نمایشی دیگر"), {text:"نام هویتی", fromProfile:false});
  assert.deepEqual(directoryUserName("نام", "خانوادگی", "نام دیگر"), {text:"نام خانوادگی", fromProfile:false});
  assert.deepEqual(directoryUserName(" ", null, null), {text:"ثبت نشده", fromProfile:false});
  assert.deepEqual(directoryUserName(null, null, undefined), {text:"ثبت نشده", fromProfile:false});
});

test("admin account identifiers display Persian digits without changing canonical transport", async () => {
  const { adminUserDigits, adminUserAsciiDigits } = await import("../src/lib/adminUserDisplay.ts");
  const canonical = "ab121212-1234-4321-8123-123456789012";
  const display = "ab۱۲۱۲۱۲-۱۲۳۴-۴۳۲۱-۸۱۲۳-۱۲۳۴۵۶۷۸۹۰۱۲";
  assert.equal(adminUserDigits(canonical), display);
  assert.equal(adminUserAsciiDigits(display), canonical);
  assert.equal(adminUserDigits("شماره ٩١2"),"شماره ۹۱۲");
  assert.equal(adminUserDigits(1250),"۱۲۵۰");
  assert.equal(adminUserAsciiDigits("۰۹١٢۳۴۵۶۷۸۹"),"09123456789");
  const { readFile } = await import("node:fs/promises");
  const directory = await readFile(new URL("../src/app/admin/users/page.tsx", import.meta.url), "utf8");
  const provisioning = await readFile(new URL("../src/app/admin/users/AccountProvisioning.tsx", import.meta.url), "utf8");
  const mobile = await readFile(new URL("../src/app/admin/users/ProvisioningMobileField.tsx", import.meta.url), "utf8");
  assert.doesNotMatch(directory, /adminUserDigits\(user.id\)/);
  assert.doesNotMatch(directory, /نام ثبت‌شده در پروفایل/);
  assert.match(directory, /encodeURIComponent\(user.id\)\}\/enabled/);
  assert.match(directory, /adminUserDigits\(name.text\)/);
  assert.match(directory, /directoryUserName\(user.firstName,user.lastName,staffRead\?null:user.profileName\)/);
  assert.doesNotMatch(provisioning, /adminUserDigits\((?:requested|record\.subject|record\.internalUserId|row\.id)\)/);
  assert.doesNotMatch(provisioning, /شناسه درخواست:|شناسه حساب:/);
  assert.match(provisioning, /name="id" value=\{requested\}/);
  assert.match(provisioning, /value=\{item.id\}/);
  assert.match(mobile, /value=\{adminUserDigits\(mobile\)\}/);
  assert.match(mobile, /setMobile\(adminUserAsciiDigits/);
  assert.match(mobile, /type="hidden" name="mobile" value=\{mobile\}/);
  assert.match(provisioning, /مدیران با نام کاربری و رمز عبور شخصی وارد می‌شوند/);
  assert.match(provisioning, /رمز یا کد تأیید در اختیار مدیر سامانه قرار نمی‌گیرد/);
  assert.doesNotMatch(provisioning + mobile, /name="(?:password|otp)"|type="password"/);
});

test("partner grant transport admits only the exact existing read, authorize, and revoke paths", async () => {
  const { isPartnerGrantRoute } = await import("../src/lib/partnerGrantRoutePolicy.ts");
  const id="11111111-1111-4111-8111-111111111111", nom="22222222-2222-4222-8222-222222222222";
  const bank="/api/v1/admin/banks/"+id+"/manager-nominations/"+nom+"/";
  const org="/api/v1/admin/organizations/"+id+"/manager-nominations/"+nom+"/";
  const ok=(p,method,body)=>isPartnerGrantRoute(new URL(p,"https://api.example.invalid"),{method,body});
  for(const p of [bank+"read-summary-grant",bank+"request-reference-grant",org+"organization-read-grant",org+"organization-beneficiary-grant"]){
    assert(ok(p,"GET"));assert(ok(p,"PUT"));assert(ok(p+"/revoke","POST"));
    assert(!ok(p,"POST"));assert(!ok(p,"DELETE"));assert(!ok(p+"/revoke","GET"));
    assert(!ok(p+"?other=1","GET"));assert(!ok(p+"#other","GET"));
    assert(!ok(p,"PUT","{}"));
  }
  for(const p of [bank+"organization-read-grant",bank+"organization-beneficiary-grant",org+"read-summary-grant",bank+"finance",bank.replace(nom,"bad")+
      "read-summary-grant",bank.replace(id,"00000000-0000-0000-0000-000000000000")+"read-summary-grant"])assert(!ok(p,"GET"));
});

test("scoped staff native logout is independently gated from admin-only and preview modes", () => {
  assert.equal(mayShowNativeAdminLogout(false, false, true, false), true);
  assert.equal(mayShowNativeAdminLogout(false, true, true, false), false);
  assert.equal(mayShowNativeAdminLogout(false, true, false, true), false);
  assert.equal(mayShowNativeAdminLogout(true, true, true, true), false);
  assert.equal(mayShowNativeAdminLogout(false, true, true, true), true);
});
