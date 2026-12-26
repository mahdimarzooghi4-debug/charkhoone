#!/usr/bin/env python3
"""Figma tenant MOCK route, financial and real-runtime isolation regression gate."""
from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PREVIEW_ROUTES = ROOT / "apps/mobile/app/preview"
failures: list[str] = []


def read(path: str) -> str:
    target = ROOT / path
    if not target.is_file():
        failures.append(f"missing {path}")
        return ""
    return target.read_text(encoding="utf-8")


def require(condition: bool, message: str) -> None:
    if not condition:
        failures.append(message)


screen = read("apps/mobile/src/preview/MockTenantScreen.tsx")
calculator = read("apps/mobile/src/preview/MockTenantCalculatorScreen.tsx")
data = read("apps/mobile/src/preview/mockTenantData.ts")
shared_calculator = read("apps/web/src/lib/sharedFinanceCalculator.ts")
provider = read("apps/mobile/src/preview/MockPreviewProvider.tsx")
root = read("apps/mobile/app/_layout.tsx")
index = read("apps/mobile/app/index.tsx")
launch = read("apps/mobile/scripts/start-preview-web.cjs")
package = json.loads(read("apps/mobile/package.json"))
dynamic = read("apps/mobile/app/preview/[screen].tsx")
preview_layout = read("apps/mobile/app/preview/_layout.tsx")
route_home = read("apps/mobile/app/preview/home.tsx")
preview_index = read("apps/mobile/app/preview/index.tsx")
preview_login = read("apps/mobile/app/preview/login.tsx")
preview_otp = read("apps/mobile/app/preview/otp.tsx")
preview_auth = read("apps/mobile/src/preview/MockPreviewAuthScreen.tsx")
android_icon_config = json.loads(read("apps/mobile/app.json"))
mobile_icon_config = read("apps/mobile/app.config.js")
route_calculator = read("apps/mobile/app/preview/calculator.tsx")
route_result = read("apps/mobile/app/preview/calculator-result.tsx")

# Figma user-flow map. Actual OIDC and bank-facing routes are intentionally separate.
figma_journey = {
    "home": "61:28",
    "calculator": "65:55",
    "calculator-result": "71:43",
    "contract-tracking": "79:41",
    "contract-lookup": "66:382",
    "financing-plans": "85:62",
    "plan-confirmation": "90:52",
    "review": "91:53",
    "rejected": "97:85",
    "approved": "910:126",
    "membership": "245:228",
    "membership-success": "184:244",
    "membership-failed": "184:298",
    "membership-pending": "184:334",
    "contribution": "91:149",
    "contribution-success": "204:425",
    "contribution-failed": "204:464",
    "contribution-pending": "204:497",
    "final-confirmation": "93:61",
    "contract-active": "93:213",
    "contracts": "102:86",
    "contract-detail": "103:89",
    "payments": "94:91",
    "receipt": "100:89",
    "payment-failed": "205:235",
    "payment-pending": "205:282",
    "profile": "104:93",
}
for name, frame in figma_journey.items():
    source = read(f"apps/mobile/app/preview/{name}.tsx")
    require(bool(source), f"Figma {frame}: missing explicit /preview/{name} route")
    if name == "calculator":
        require('return <MockTenantCalculatorScreen />;' in source, "Figma 65:55 must render its own editable calculator")
    else:
        require(f'screen="{name}"' in source, f"Figma {frame} must render the matching MOCK screen")
for name in ("payment-terminated", "preview-index"):
    target = PREVIEW_ROUTES / (("index" if name == "preview-index" else name) + ".tsx")
    require(target.is_file(), f"missing fallback /preview/{name}")
require('screen="home"' in route_home, "home needs explicit Figma 61:28 route")
require('MockTenantCalculatorScreen' in route_calculator, "calculator must use Figma 65:55")
# A single continuous RTL slider rail with fill and thumb sharing right origin.
for token in (
    'sliderTrack: { position: "relative", height: 38',
    'sliderBase: { position: "absolute", top: 17, left: 0, right: 0',
    'sliderFill: { position: "absolute", top: 17, right: 0',
    'sliderThumb: { position: "absolute", top: 10',
    'style={[styles.sliderFill, { width: percentage }]}',
    'style={[styles.sliderThumb, { right: `${progress * 100}%` as `${number}%` }]}',
    'onResponderMove={event => moveTo(event.nativeEvent.locationX)}',
):
    require(token in calculator, f"continuous editable calculator slider regression: {token}")
require('sliderFill: { position: "absolute", top: 17, right: 0, height: 4, backgroundColor: colors.primary' in calculator,
    "calculator progress fill must start from right zero")

require('screen="calculator-result"' in route_result, "result must map to Figma 71:43")

# No label or destination may accidentally fall through to /preview/undefined.
for to in re.findall(r'\bto="([a-z][a-z-]*)"', screen):
    require((PREVIEW_ROUTES / (to + ".tsx")).is_file(), f"missing explicit MOCK Button destination: {to}")
for to in re.findall(r'href="/preview/([a-z][a-z-]*)"', screen + calculator):
    require((PREVIEW_ROUTES / (to + ".tsx")).is_file(), f"missing explicit MOCK Link destination: {to}")
for to in re.findall(r'router\.(?:push|replace)\("/preview/([a-z][a-z-]*)"\)', screen + calculator):
    require((PREVIEW_ROUTES / (to + ".tsx")).is_file(), f"missing explicit router destination: {to}")
require('["قراردادها", "contracts",' in screen, "bottom navigation must open Figma Contracts / Overview")
require('["دریافت و پرداخت", "payments",' in screen, "bottom navigation must open Figma Payments / Overview")
require('["حساب من", "profile",' in screen, "bottom navigation must open Figma Account / Profile")
require('["خانه", "home",' in screen, "bottom navigation must open Figma Tenant Home")
require('to="contract-tracking"' in screen and 'router.push("/preview/contract-lookup")' in screen and 'to="financing-plans"' in screen, "calculator result must pass through the two Figma contract screens")
# Figma 66:382: two actual selectable role cards, both continued into distinct MOCK flows.
# Figma 04 - Owner Mobile: six complete click-through MOCK screens, not real owner routes.
owner_screen = read("apps/mobile/src/preview/MockOwnerScreen.tsx")
owner_frames = {
    "owner-connected": ('connected', "112:16"),
    "owner-settlement-preference": ('settlement-preference', "136:150"),
    "owner-final-confirmation": ('final-confirmation', "116:140"),
    "owner-active": ('active', "118:154"),
    "owner-receive-pay": ('receive-pay', "118:251"),
    "owner-terminated": ('terminated', "204:345"),
    "owner-account": ('account', "auxiliary MOCK account"),
}
for route, (state, frame) in owner_frames.items():
    content = read(f"apps/mobile/app/preview/{route}.tsx")
    require(f'<MockOwnerScreen screen="{state}" />' in content, f"owner Figma {frame} needs explicit route {route}")
for token in (
    'ownerSettlement', 'setOwnerSettlement', 'type MockOwnerSettlement = "monthly" | "fund"',
):
    require(token in provider, f"owner settlement preference continuity missing: {token}")
for token in (
    'case "connected"', 'case "settlement-preference"', 'case "final-confirmation"',
    'case "active"', 'case "receive-pay"', 'case "terminated"',
    'ownerAssets.settlementRadioSelected', 'onSelect={setOwnerSettlement}',
    'financialModel.ownerGrossReceipt', 'financialModel.ownerNetReceiptExample',
    'financialModel.financing', 'financialModel.monthlyRent',
    'consent', 'to="owner-final-confirmation"', 'to="owner-receive-pay"',
    'to="owner-terminated"', 'تجمیع دریافتی در صندوق',
    'هیچ پولی وارد صندوق نمی‌شود',
):
    require(token in owner_screen, f"owner MOCK / Figma 04 missing: {token}")
# The Figma owner navigation and RTL/number regression: a unique active icon
# and semantic selected state must work on ALL four overview tabs, not just
# Home and Payments. Owner demo routes never fall into tenant tab destinations.
for token in (
    'type OwnerNavTab = "home" | "payments" | "contracts" | "profile"',
    'activeNav = "contracts"', 'activeNav = "payments"',
    'activeNav = "home"', 'activeNav = "profile"',
    'tab: "profile"', 'tab: "contracts"', 'tab: "payments"', 'tab: "home"',
    'route: "owner-account"', 'route: "owner-connected"',
    'route: "owner-receive-pay"', 'route: "owner-active"',
    'const selected = active === tab',
    'accessibilityState={{ selected }}',
    'uri={selected ? activeIcon : inactive}',
    'figmaAssets.profileUser', 'figmaAssets.contractsFileText',
    'figmaAssets.paymentsCreditCard', 'figmaAssets.homeActive',
    'height: 84, backgroundColor: colors.page',
    'navSelected: { color: colors.accent',
    'flexDirection: "row-reverse", gap: 8',
    'function OwnerText(', 'function OwnerRow(',
    'localizeOwnerDigits(label)', 'localizeOwnerDigits(value)',
    'textAlign: "right", writingDirection: "rtl"',
    'textAlign: "left", writingDirection: "rtl"',
):
    require(token in owner_screen, f"owner RTL/Persian/tab-state regression: {token}")
owner_nav = owner_screen.split('function OwnerFooterNav(')[1].split('function SettlementOption(')[0]
for invalid in ('"/preview/home"', '"/preview/payments"', '"/preview/contracts"', '"/preview/profile"'):
    require(invalid not in owner_nav, f"owner bottom navigation must not enter tenant screen: {invalid}")
require('value.replace(/[0-9٠-٩]/g' in owner_screen,
    "owner visible string numerals must use a single Persian localization boundary")
require('return <Text {...props} style={[styles.ownerText, style]}>{localized}</Text>' in owner_screen,
    "owner text localization must render a native Text rather than recurse")
require('ownerAssets.navCreditCardActive' not in owner_nav, "active payment icon must not appear on every owner tab")
require('financialModel.monthlyInterest' not in owner_screen, "owner flow must not display tenant monthly bank interest as owner income")
for word in ("۵۵٬۵۰۰٬۰۰۰", "۳۹۴٬۵۰۰٬۰۰۰", "۴۵۰٬۰۰۰٬۰۰۰ تومان"):
    require(word not in owner_screen, f"unapproved old Figma owner financial sample must not be a live amount: {word}")
for forbidden in ("@/api/", "useMobileAuth", "getMobileBootstrap"):
    require(forbidden not in owner_screen, f"owner preview must not access live auth/bank/contract/payment: {forbidden}")
require('router.push(pdfRole === "Tenant" ? "/preview/financing-plans" : "/preview/owner-connected")' in screen,
    "role selection must branch to the full MOCK owner-connected flow")
owner_route = read("apps/mobile/app/preview/owner-contract.tsx")
require('screen="owner-contract"' in owner_route, "owner role requires its own explicit MOCK route")
require('type MockContractRole = "Tenant" | "Owner"' in provider, "role selection type must distinguish tenant and owner")
require('contractRole' in provider and 'setContractRole' in provider, "role selection must persist in preview provider")
require('function ContractRoleCard' in screen, "Figma 66:382 must render selectable role cards")
for token in (
    'role="Owner"', 'role="Tenant"', 'pdfRole === "Owner"', 'pdfRole === "Tenant"',
    'selected={pdfRole === "Owner"}', 'selected={pdfRole === "Tenant"}',
    'onPress={setPdfRole}', 'accessibilityRole="radio"',
    'figmaAssets.roleSelected', 'figmaAssets.roleUnselected',
    'router.push(pdfRole === "Tenant" ? "/preview/financing-plans" : "/preview/owner-connected")',
    'case "owner-contract"', 'back="contract-lookup"',
):
    require(token in screen, f"Figma 66:382 role selection missing: {token}")
require('screen !== "contract-lookup" && screen !== "owner-contract"' in screen, "owner and role choice must not display tenant tab navigation")
upload_section = screen.split('case "contract-tracking": body = <>')[1].split('case "contract-lookup": {')[0]
require('<ContractPdfPicker onRead=' in upload_section and 'TextInput' not in upload_section,
        "Android intake must use the contract PDF picker rather than entering a code")
role_section = screen.split('case "contract-lookup": {')[1].split('case "owner-contract": body = <>')[0]
require('نقش خود را انتخاب کنید' in role_section and 'contractReviewSections.map' in role_section and
        '"address", "postalCode", "plate"' in screen and 'استعلام نشده است' in role_section and
        'toPersianContractText(item?.value ?? "")' in role_section,
        "review must show editable Persian contract/property fields and disclaim verification")
require('Exclude<ContractField, "trackingCode">' in screen and
        'toPersianContractText(contractPdf.trackingCode.value)' in role_section,
        "only display the tracking code when it was extracted from the PDF")
owner_section = screen.split('case "owner-contract": body = <>')[1].split('case "financing-plans": {')[0]
require('to="financing-plans"' not in owner_section and 'mockFinancialModel.monthlyInterest' not in owner_section, "owner MOCK must not inherit tenant financing or monthly bank interest")
require('router.push("/preview/contract-lookup")' in screen, "MOCK inquiry must navigate on explicit user action")
require('برای شروع، شرایط تأمین مالی را محاسبه کنید یا فایل PDF قرارداد خودنویس را برای ثبت قرارداد انتخاب کنید.' in screen, "mobile home must explain the PDF flow")
require('href="/preview/calculator"' in screen, "home orange CTA must open Figma 65:55")
require('href="/preview/calculator-result"' in calculator, "Figma 65:55 CTA must open Figma 71:43")

require('return <Redirect href="/preview/login" />;' in dynamic, "unknown preview link must go to login")
require('return <Redirect href="/preview/login" />;' in preview_index, "preview index must show login before home")
require('return <MockPreviewAuthScreen step="login" />;' in preview_login, "preview login route is missing")
require('return <MockPreviewAuthScreen step="otp" />;' in preview_otp, "preview OTP route is missing")
require("PreviewAuthGate" in preview_layout and "previewSignedIn" in preview_layout and
        'pathname === "/preview/login"' in preview_layout and
        'pathname === "/preview/otp"' in preview_layout and
        'return <Redirect href="/preview/login" />' in preview_layout,
        "all unauthenticated preview deep links must display login")
require('router.push("/preview/otp")' in preview_auth and
        'router.replace("/preview/home")' in preview_auth and
        "enterPreview();" in preview_auth and "No SMS is sent" in preview_auth,
        "login -> OTP -> explicitly mock entry flow missing")
require('useState(false)' in provider and "previewSignedIn" in provider and
        'useState("")' in provider, "preview auth state must be ephemeral and default signed out")
require(android_icon_config["expo"]["android"]["adaptiveIcon"]["backgroundColor"] == "#FFFFFF",
        "Android adaptive launcher icon must have a white background")
splash_plugin = next((plugin for plugin in android_icon_config["expo"]["plugins"]
                      if isinstance(plugin, list) and plugin[0] == "expo-splash-screen"), None)
require(splash_plugin is not None and splash_plugin[1].get("backgroundColor") == "#0D3B36",
        "native launch splash must use the Charkhoone brand green")
require(splash_plugin is not None and
        splash_plugin[1].get("image") == "./assets/charkhoone-adaptive-icon-foreground.png" and
        splash_plugin[1].get("imageWidth") == 160,
        "native Android splash must generate a foreground drawable for AAPT linking")
require("const ICON_SCALE = 0.56;" in mobile_icon_config,
        "launcher icon artwork must use the slightly smaller approved scale")
require('assets/charkhoone-launcher-source.svg' in mobile_icon_config and
        '../web/src/app/icon.svg' not in mobile_icon_config and
        bool(read("apps/mobile/assets/charkhoone-launcher-source.svg")),
        "mobile launcher must be independent of horizontal web logo changes")
require('safe: { flex: 1, backgroundColor: colors.primary }' in preview_auth and
        'page: { flexGrow: 1, backgroundColor: colors.primary' in preview_auth,
        "the first MOCK mobile login screen must use the Charkhoone brand green background")
# Approved individual Figma nodes, not a white-card approximation of the board.
# Figma 41:8: 350px hero, dark green page, edge-aligned title and input,
# pale 48px action, footer pinned via a flex spacer.
# Figma 39:26: same hero, number/edit row, five 48x56 digit slots.
for token in (
    '<BrandLogo variant="hero" />',
    '<LegalText />',
    'paddingHorizontal: 20, paddingTop: 60, paddingBottom: 40',
    'otpLogoSpacer: { height: 24',
    'titleGroup: { width: "100%", gap: 12',
    'fontSize: 20, lineHeight: 28',
    'fontSize: 16, lineHeight: 26',
    'mobileInput: { width: "100%", height: 48, backgroundColor: colors.surface',
    'digitBox: { height: 56, width: 48',
    'cta: { width: "100%", height: 48, borderRadius: radii.md, backgroundColor: colors.page',
    'ورود یا ثبت نام',
    'دریافت کد تأیید',
    'پنج رقمِ نمونه وارد کنید. در پیش‌نمایش، پیامکی ارسال یا بررسی نمی‌شود.',
    'تأیید و ادامه',
    'پیش‌نمایش: هیچ پیامکی ارسال یا بررسی نمی‌شود.',
):
    require(token in preview_auth, f"Figma login 41:8 / OTP 39:26 visual regression: {token}")
require('styles.card' not in preview_auth and 'styles.brand' not in preview_auth,
        "Figma login/OTP must not be enclosed in the old white preview card/banner")
require('No SMS is sent' in preview_auth and 'enterPreview();' in preview_auth,
        "Figma styling must preserve isolated and explicit MOCK-only entry")
require('gradeDropdownOpen' in calculator and '<Modal visible={gradeDropdownOpen}' in calculator and
        'Object.entries(MOCK_CREDIT_GRADE_RATIOS).map(([grade, ratio])' in calculator and
        'accessibilityState={{ selected: selfReportedGrade === grade }}' in calculator and
        'setSelfReportedGrade(grade); setGradeDropdownOpen(false)' in calculator and
        'gradeRow:' not in calculator and 'gradeOption:' not in calculator,
        "credit grades must be a single accessible dropdown with 15 choices, not tiles")
expected_grades = {f"{letter}{index}": percent for letter, percent in
                   [("A", 55), ("B", 45), ("C", 40), ("D", 35), ("E", 30)]
                   for index in (1, 2, 3)}
parsed_grades = {grade: int(ratio) for grade, ratio in
                 re.findall(r"\b([A-E][1-3]):\s*(\d+)", data)}
require(parsed_grades == expected_grades, "all fifteen grade-to-ratio mappings must remain unchanged")

require('MockPreviewProvider' in preview_layout, "MOCK financial state must survive page transitions")
for token in ('useSegments', 'segments[0] === "preview"', 'if (segments[0] === "preview") return <AuthenticatedStack status="unauthenticated" preview />;'):
    require(token in root, f"preview must bypass OIDC runtime provider: {token}")
require('EXPO_PUBLIC_CHARKHOONE_MOCK_PREVIEW === "1"' in index, "explicit preview flag missing")
require('const previewBundle =' in root and
        'EXPO_PUBLIC_CHARKHOONE_MOCK_PREVIEW === "1"' in root and
        'EXPO_PUBLIC_CHARKHOONE_DEMO_APK === "1"' in root and
        'if (previewBundle) return <AuthenticatedStack status="unauthenticated" preview />;' in root,
        "opted-in demo bundles must not mount real OIDC provider at root entry")
require('Platform.OS === "web"' in index and
        'EXPO_PUBLIC_CHARKHOONE_DEMO_APK === "1"' in index and
        'previewWeb || demoApk ? <Redirect href="/preview/login" /> : <LiveIndex />' in index,
        "only explicitly opted-in preview/web-demo APK may bypass real OIDC and must start at login")
require("navigationAccess(status, preview)" in root and '<Stack.Protected guard={access.account}>' in root and
        '<Stack.Protected guard={access.signIn}>' in root and '<Stack.Protected guard={access.legal}>' in root,
        "preview navigator must never register live protected/auth/legal screens without the OIDC provider")
require('"/(auth)/login"' in index, "real auth entry must remain the default")
require('EXPO_PUBLIC_CHARKHOONE_MOCK_PREVIEW: "1"' in launch, "preview launch must opt in explicitly")
require(package["scripts"].get("preview:web") == "node ./scripts/start-preview-web.cjs", "single-command local web preview missing")

for token in (
    "calculateMockFinancialModel", "calculateFinancing({ cashDeposit: deposit, monthlyRent: rent, financingPercent: MOCK_CREDIT_GRADE_RATIOS[selfReportedGrade] ?? 40, bankAnnualRate })",
    "MOCK_CASH_DEPOSIT_MAX", "MOCK_MONTHLY_RENT_MAX",
):
    require(token in data, f"shared approved financial formula missing: {token}")
for token in ("Math.round(rent / 0.03)", "Math.round(fullDeposit * financingPercent / 100)",
              "Math.round(financing * bankAnnualRate / 100 / 12)", "financingGaugeProgress"):
    require(token in shared_calculator, f"shared finance engine missing: {token}")
require("useState(500_000_000)" in provider and "useState(20_000_000)" in provider and 'useState("23")' in provider and 'useState("C3")' in provider,
        "C3 default inputs changed")
for token in ("cashDeposit", "monthlyRent", "setCashDeposit", "setMonthlyRent", "financialModel", "setFinancingPlan", "setMembership"):
    require(token in provider, f"MOCK state continuity missing: {token}")
# Visual-structure regression: guard Figma's distinct screen hierarchies; this does
# not replace a human screenshot comparison on iPhone 16 at 393x852.
for token in (
    'financingGaugeProgress', 'resultGaugeSection', 'resultGridRow', 'ResultMetricCard',
    'resultBenefit', 'resultActions', 'FinancingPlanCard', 'planCardSelected',
    'planBadgeSelected', 'planActions', 'StatusHero', 'ProgressStepper',
    'figmaAssets.reviewStepDone', 'figmaAssets.reviewStepCurrent',
    'MembershipOption', 'membershipCardSelected', 'accentOutlineCard',
    'contractOverviewCard', 'profileTop', 'paymentTrack',
):
    require(token in screen, f"Figma mobile visual structure missing: {token}")
require('actions = <View style={styles.resultActions}>' in screen, "result CTA should be outside the scrolling body")
require('actions = <View style={styles.planActions}>' in screen, "financing-plan CTA should be outside the scrolling body")
require('!actions && screen !== "contract-lookup"' in screen, "avoid showing the tenant bottom bar on Figma result/financing screens")

require('financialModel: mockFinancialModel' in screen, "home/results/plans/contract/payments must use edited values")
for token in ("onResponderMove", "TextInput", "setCashDeposit", "setMonthlyRent", "financialModel.monthlyInterest", "setSelfReportedGrade", "خوداظهاری (تأییدنشده)"):
    require(token in calculator, f"editable Figma calculator missing: {token}")
require("۱۸٬۵۰۰٬۰۰۰" not in calculator and "۴۵۰٬۰۰۰٬۰۰۰" not in calculator, "old Figma numbers must not override C3")
require("۱۸٬۵۰۰٬۰۰۰" not in screen and "۴۵۰٬۰۰۰٬۰۰۰" not in screen, "old Figma numbers must not override walkthrough")
require('homeNoticeText: { flex: 1, minWidth: 0' in screen and 'flexDirection: "row-reverse"' in screen, "RTL green home notice regressed")
require('عضویت' not in screen.split('function BottomNav')[1].split('function PreviewSummaryCard')[0], "membership must not displace Figma account tab")
for forbidden in ("@/api/", "useMobileAuth", "getMobileBootstrap"):
    require(forbidden not in screen + calculator + provider, f"MOCK must not access real API or auth: {forbidden}")

if failures:
    raise SystemExit("\n".join("mobile MOCK preview verification failed: " + e for e in failures))
print(f"Verified {len(figma_journey)} explicit Figma MOCK routes, navigation destinations, C3 calculations, and OIDC isolation")
