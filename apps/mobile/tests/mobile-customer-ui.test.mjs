import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { applicationStatusLabel, bankApprovalStatusLabel } from "../src/api/contractRegistrationData.ts";
import { financialStatusLabel } from "../src/api/financialActivityData.ts";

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
  assert.match(root, /animation: "none", gestureEnabled: false/);
  const primary = source("../src/components/PrimaryNavigation.tsx");
  assert.match(primary, /router\.replace\(tab\.route\)/);
  assert.doesNotMatch(primary, /router\.push\(/);
  for (const [file, tab] of [["(tenant)/home", "home"], ["(tenant)/payments", "payments"], ["(shared)/contracts", "contracts"], ["(shared)/profile", "profile"]]) {
    const page = source(`../app/${file}.tsx`);
    assert.match(page, /import \{ SafeAreaView \} from "react-native-safe-area-context"/);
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
  for (const route of ["contract-tracking", "rent-estimate", "membership-status"]) assert.ok(home.includes(route));
  for (const route of ["/legal/terms", "/legal/privacy"]) assert.ok(account.includes(route));
  const template = source("../../../deploy/keycloak/otp-spi/src/main/resources/theme-resources/templates/charkhoone-otp-login.ftl");
  assert.ok(!template.includes("ck-showcase"));
  assert.ok(template.includes("<@otpForm/>"));
});
