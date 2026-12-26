import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { applicationStatusLabel, bankApprovalStatusLabel } from "../src/api/contractRegistrationData.ts";
import { financialStatusLabel } from "../src/api/financialActivityData.ts";
import { localizeDisplayText, toPersianContractText } from "../src/pdf/contractPdfTypes.ts";
import { getRentQuote } from "../src/api/rentEstimate.ts";

const source = path => readFileSync(new URL(path, import.meta.url), "utf8");

test("unknown statuses do not expose internal text, known financial decisions remain distinct", () => {
  for (const label of [applicationStatusLabel, bankApprovalStatusLabel, financialStatusLabel]) {
    assert.equal(label("internal-new-enum"), "وضعیت نامشخص");
  }
  assert.notEqual(financialStatusLabel("Succeeded"), financialStatusLabel("Failed"));
  assert.notEqual(bankApprovalStatusLabel("Approved"), bankApprovalStatusLabel("Declined"));
  assert.notEqual(applicationStatusLabel("Draft"), applicationStatusLabel("Rejected"));
});

test("primary pages are independent and legal navigation retains the auth provider", () => {
  const root = source("../app/_layout.tsx");
  assert.doesNotMatch(root, /segments\[0\]\s*===\s*"legal"/);
  assert.match(root, /<MobileAuthProvider>/);
  assert.match(root, /<Stack.Protected guard=\{access.account\}>/);
  assert.match(root, /<Stack.Protected guard=\{access.legal\}>/);
  assert.match(root, /<LiveNavigator \/>/);
  assert.match(root, /animation: "none", gestureEnabled: false/);
  const primary = source("../src/components/PrimaryNavigation.tsx");
  assert.match(primary, /router\.replace\(tab\.route\)/);
  assert.doesNotMatch(primary, /router\.push\(/);
  for (const [file, tab] of [["(tenant)/home", "home"], ["(tenant)/payments", "payments"], ["(shared)/contracts", "contracts"], ["(shared)/profile", "profile"]]) {
    const page = source(`../app/${file}.tsx`);
    assert.match(page, /import \{ (SafeAreaView|BrandedSafeArea) \}/);
    assert.ok(page.includes(`<PrimaryNavigation active="${tab}"`));
  }
  assert.match(source("../src/components/LegalDocumentScreen.tsx"), /router\.canGoBack\(\)[\s\S]*router\.back\(\)/);
});

test("dashboard, account and login omit implementation details but retain real actions", () => {
  const home = source("../app/(tenant)/home.tsx");
  const account = source("../app/(shared)/profile.tsx");
  for (const label of ["منبع داده", "Bearer OIDC", "PostgreSQL", "persist‌شده", "authoritative", "backend"]) {
    assert.ok(!home.includes(label), label);
  }
  assert.ok(!account.includes("User ID:"));
  assert.ok(!account.includes("PaymentInstruction"));
  assert.ok(!account.includes("خلاصه حساب")&&!account.includes("اعلان‌های حساب"));
  assert.ok(account.includes("EditableMobileAccount")&&account.includes("saveCustomerNationalId")&&account.includes("ذخیره کد ملی"));
  for (const route of ["contract-tracking", "rent-estimate", "membership-status"]) assert.ok(home.includes(route));
  for (const route of ["/legal/terms", "/legal/privacy"]) assert.ok(account.includes(route));
  const template = source("../../../deploy/keycloak/otp-spi/src/main/resources/theme-resources/templates/charkhoone-otp-login.ftl");
  assert.ok(!template.includes("ck-showcase"));
  assert.ok(template.includes("<@otpForm/>"));
});


test("Persian display text converts Latin and Arabic-Indic digits without changing values", () => {
  const mixed = "طرح A1، نسخه 2.٣، تاریخ 1405/01/٠٢، کد 0100000000007";
  const localized = "طرح A۱، نسخه ۲.۳، تاریخ ۱۴۰۵/۰۱/۰۲، کد ۰۱۰۰۰۰۰۰۰۰۰۰۷";
  assert.equal(toPersianContractText(mixed), localized);
  assert.equal(toPersianContractText(localized), localized);
  const element = { type: "nested", key: "ref-1", props: { children: "2" } };
  // Nested React elements render their own children; their keys, identity and
  // props are deliberately untouched by the outer presentation boundary.
  const original = [mixed, 0, [23, element], false, null];
  const displayed = localizeDisplayText(original);
  assert.deepEqual(displayed, [localized, "۰", ["۲۳", element], false, null]);
  assert.strictEqual(displayed[2][1], element);
  assert.equal(original[0], mixed);
  assert.equal(original[2][0], 23);
  assert.equal(element.key, "ref-1");
});

test("real screens render through the Persian text boundary, without changing original route paths", () => {
  const textBoundary = source("../src/components/PersianText.tsx");
  assert.match(textBoundary, /<NativeText \{\.\.\.props\}/);
  assert.match(textBoundary, /localizeDisplayText\(children\)/);
  assert.match(textBoundary, /accessibilityLabel.*toPersianContractText\(accessibilityLabel\)/);
  for (const file of [
    "(owner)/contract-active", "(shared)/contract-confirmation", "(shared)/contract-tracking",
    "(shared)/contracts", "(shared)/profile", "(shared)/sign-out",
    "(tenant)/home", "(tenant)/rent-estimate", "(tenant)/credit-verification",
    "(tenant)/financing-plans", "(tenant)/plan-confirmation", "(tenant)/financing-under-review",
    "(tenant)/financing-approved", "(tenant)/financing-not-approved",
    "(tenant)/membership-status", "(tenant)/payments"
  ]) {
    assert.match(source(`../app/${file}.tsx`), /import \{ PersianText as Text \}/, file);
  }
  for (const component of ["AppButton", "AppTextField", "AppHeader", "PrimaryNavigation", "MobileNotifications", "EditableMobileAccount", "LegalDocumentScreen"]) {
    assert.match(source(`../src/components/${component}.tsx`), /import \{ PersianText as Text \}/, component);
  }
  const calc = source("../app/(tenant)/rent-estimate.tsx");
  assert.match(calc, /value=\{formatTomanInput\(cash\)\}/);
  assert.match(calc, /value=\{formatTomanInput\(rent\)\}/);
  assert.match(calc, /getFinancingQuote\(apiRequest, policy, cash, rent, grade, rate, controller.signal\)/);
  assert.match(calc, /value=\{toPersianContractText\(rate\)\}/);
  for (const label of ["برآورد شرایط تأمین مالی", "رهن کامل", "آورده نقدی مستأجر", "پرداخت ماهانه مستأجر", "سود ماهانه", "مجموع سود ۱۲ ماه", "ناخالص دریافتی مالک", "کارمزد خدمات (۰.۵٪)", "خالص دریافتی ماهانه مالک", "خالص دریافتی ۱۲ ماه"]) {
    assert.ok(calc.includes(label), label);
  }
});

test("calculator Persian digits are display-only and quotes retain canonical numeric payloads", async () => {
  let requestPath;
  const response = {fullDepositRial: "9007199254740993000", conversionRatio: "0.03"};
  const quote = await getRentQuote(async(path) => {
    requestPath = path;
    return response;
  }, toPersianContractText("0100"), toPersianContractText("١٠"));
  assert.equal(requestPath, "/api/v1/public/calculator?cashDepositRial=100&monthlyRentRial=10");
  assert.deepEqual(quote, response);
});

test("status inset and compact single result retain the original green hero", () => {
 const inset=source("../src/components/BrandedSafeArea.tsx");assert.match(inset,/edges=\{\["top"\]\}/);assert.match(inset,/backgroundColor: colors.primary/);for(const file of ["(shared)/profile","(shared)/contract-tracking","(tenant)/rent-estimate","(tenant)/financing-under-review"])assert.match(source(`../app/${file}.tsx`),/BrandedSafeArea/);
 const calc=source("../app/(tenant)/rent-estimate.tsx");assert.equal(calc.split("پرداخت‌های مستأجر").length-1,1);assert.match(calc,/styles\.rangeLeftText\]\}>حداکثر ۵۵٪/);assert.match(calc,/hero: \{ backgroundColor: colors.primary, borderRadius: radii.md, padding: 15, gap: 6/);assert.match(calc,/metricRow: \{ flexDirection: "row-reverse"/);
});

test("other native pages with light system icons use a dark green safe area",()=>{
 for(const name of ["(owner)/contract-active","(shared)/contract-confirmation","(shared)/contracts","(shared)/properties","(shared)/tenant-contract-terms","(tenant)/credit-verification","(tenant)/financing-approved","(tenant)/financing-not-approved","(tenant)/financing-plans","(tenant)/home","(tenant)/membership-status","(tenant)/payments","(tenant)/plan-confirmation"]){assert.match(source(`../app/${name}.tsx`),/safe:\s*\{\s*flex:\s*1,\s*backgroundColor:\s*colors\.primary/);}
 assert.match(source("../app/_layout.tsx"),/<StatusBar style="light"/);
});

test("customer copy hides internal bank IDs and technical service terminology",()=>{
 const plan=source("../app/(tenant)/financing-plans.tsx");
 assert.doesNotMatch(plan, /\{plan\.bankId\}|شناسه بانک/);
 assert.match(plan, /params: \{ applicationId: mode\.applicationId, planId: plan\.planId, version: plan\.version \}/);
 const verification=source("../app/(tenant)/credit-verification.tsx");
 assert.match(verification,/لطفاً کمی بعد دوباره تلاش کنید/);
 assert.doesNotMatch(verification,/وضعیت سرویس|هزینه استعلام|<AppTextField/);
 const contract=source("../app/(shared)/contract-tracking.tsx");
 assert.match(contract,/با بررسی شماره موبایل و کد ملی خود موافقم/);
 assert.match(contract,/accessibilityRole="checkbox"/);
});
