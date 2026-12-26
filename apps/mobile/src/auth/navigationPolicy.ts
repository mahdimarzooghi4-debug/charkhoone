import type { MobileAuthStatus } from "./mobileAuthorization";

// Root-stack route names, not URL prefixes. The customer groups intentionally
// remain in the same stack so existing push/replace/back behavior is unchanged.
// The route-manifest test requires every real route to be classified here.
export const ACCOUNT_SCREEN_NAMES = [
  "(tenant)/home",
  "(owner)/contract-active",
  "(owner)/contract-connected",
  "(owner)/contract-terminated",
  "(owner)/final-confirmation",
  "(owner)/receive-pay",
  "(owner)/settlement-preference",
  "(shared)/change-mobile",
  "(shared)/contract-confirmation",
  "(shared)/contract-tracking",
  "(shared)/contracts",
  "(shared)/contracts-terminated",
  "(shared)/profile",
  "(shared)/profile-photo",
  "(shared)/properties",
  "(shared)/role-selection",
  "(shared)/sign-out",
  "(shared)/tenant-contract-terms",
  "(shared)/verify-new-mobile",
  "(tenant)/calculator",
  "(tenant)/calculator-result",
  "(tenant)/contract-active",
  "(tenant)/contract-detail",
  "(tenant)/contract-detail-terminated",
  "(tenant)/contribution-payment-failed",
  "(tenant)/contribution-payment-pending",
  "(tenant)/contribution-payment-success",
  "(tenant)/contribution-required",
  "(tenant)/credit-verification",
  "(tenant)/final-confirmation",
  "(tenant)/financing-approved",
  "(tenant)/financing-not-approved",
  "(tenant)/financing-plans",
  "(tenant)/financing-under-review",
  "(tenant)/home-review",
  "(tenant)/home-terminated",
  "(tenant)/installment-payment-failed",
  "(tenant)/installment-payment-pending",
  "(tenant)/installment-payment-success",
  "(tenant)/membership",
  "(tenant)/membership-payment-failed",
  "(tenant)/membership-payment-pending",
  "(tenant)/membership-payment-success",
  "(tenant)/membership-status",
  "(tenant)/payments",
  "(tenant)/payments-terminated",
  "(tenant)/plan-confirmation",
  "(tenant)/receipt",
  "(tenant)/rent-estimate",
  "(auth)/identity",
  "(auth)/identity-error",
  "(auth)/otp-error",
] as const;
export const SIGN_IN_SCREEN_NAMES = ["(auth)/login", "auth/callback", "(auth)/otp"] as const;
export const LEGAL_SCREEN_NAMES = ["legal/terms", "legal/privacy"] as const;
export const COMMON_SCREEN_NAMES = ["preview", "index"] as const;

export function navigationAccess(status: MobileAuthStatus, preview: boolean) {
  return {
    account: !preview && status === "authenticated",
    signIn: !preview && status !== "authenticated",
    legal: !preview,
  };
}
