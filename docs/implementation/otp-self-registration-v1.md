# Owner and tenant self-registration

The existing Keycloak OTP browser execution offers self-registration when explicitly enabled. Web and mobile retain separate OIDC clients and PKCE contracts. A person registers once with a verified mobile and may use the same account as an owner or tenant. Registration grants no application roles, entity membership, contract ownership or financial authority.

## Flow

1. The user selects registration, enters the mobile and explicitly requests a code. The issuer binds the request to its realm, client and authentication session. The existing PostgreSQL OTP store and SMS transport enforce the approved shared budgets, expiry and attempts.
2. After committed OTP consumption, the registry reserves the number and a new random Keycloak subject. Only the newly committed reservation returns that subject. Keycloak creates a new account with the verified number as its username and no roles or default actions. A username collision fails without adopting an existing account.
3. A separate browser action allows Keycloak to commit the new account and session. The reverse, service-authenticated evidence channel checks the exact account, username and session. The registry binds only the reserved subject to the original consumed challenge. Replay and conflicting registrations fail closed.
4. After the binding succeeds, the customer proceeds to the OIDC callback without creating a password. The former password checkbox and server-side request are removed; even a forged legacy `setPassword` field cannot schedule an action. OTPs pass only through the protected issuer bridge and SMS transport and are never shown to administrators.

The verified mobile is used as the Keycloak username; existing accounts and credentials are not modified. This can appear in Keycloak's preferred_username claim and administrative views. Review token mappers and logging for the approved privacy policy before release. Phone changes, recovery, staff onboarding and privileged-user OTP are separate flows.

## Configuration and activation

Everything remains off by default. No production realm, schema, SMS or deployment is changed by this code.

- Build the provider with Java 21 and `bash scripts/identity/build-otp-provider.sh /path/to/keycloak-26.7.3 /path/to/charkhoone-otp.jar`. The CI probe is excluded.
- The Keycloak browser execution is `charkhoone-otp-login-candidate`. The existing login environment settings, client allowlist and separate evidence client are required. Set `CHARKHOONE_OTP_REGISTRATION_ENABLED=true` only for approved customer client flows. Preserve the existing privileged authentication policy.
- Configure the realm user profile so phone-only customers can pass Keycloak's profile verification without an email, first name or last name. Review the impact on staff onboarding before changing a shared realm. Keep username changes and unverified phone reassignment unavailable to users.
- API opt-in uses `IdentityOtp:Enabled`. Configure `Authentication:Authority`, `Authentication:Audience`, and `IdentityOtp:BridgeAudience`, `ServiceClient`, `ServiceSubject`, `Realm`, `AllowedClients`, `EvidenceClient`, `EvidenceSecret`, `CustomerRoleId`, `AllowedRoleIds`, `ConnectionString`, `MacKeyId` and `MacKeyBase64`. Client and role lists are comma-separated. Use separate confidential service identities with the exact audiences and restricted privileges described in the existing OTP bridge documentation.
- Configure the existing `IdentityMessaging:Mode=SmsIr` and its protected SMS credentials. The separate OTP database needs the reviewed `otp-challenge-store-candidate.sql` schema, least-privilege grants and an explicitly approved `identity_otp.admission_policy` global budget. The SQL is not an automatic migration. Keep internal bridge routes off public ingress. No production budget or secret is supplied.
- The role allowlist is for previously approved ordinary login roles. Newly provisioned roleless accounts can use OTP only when the registry proves this protocol created them. Contract and financial checks remain independent.

If reservation, account creation or binding has an uncertain outcome, the flow stops. A pending reservation is never released or reassigned automatically. Reconciliation, retention, privacy review, ingress abuse controls and live SMS acceptance are required before activation. A completed binding does not guarantee delivery of an OAuth code if the subsequent session fails. The user can retry login with the bound number.

## Verification

The existing CI rehearsal exercises real Keycloak, HTTPS service authentication, the PostgreSQL store and registry, and a disposable SMS sink. It covers mobile and web registration, wrong and correct codes, no password or required action for either customer client, a forged legacy password flag, cross-client subsequent OTP login of the same subject, and separate staff/partner password verification. It uses no live SMS or production accounts. The PostgreSQL tests cover duplicate reservation, wrong subject, wrong session and replay.

## 2026-12-24 customer OTP-only release candidate

The owner/tenant customer web client `charkhoone-customer-web`, native mobile client `charkhoone-mobile`, and disposable `charkhoone-mobile-stage` are customer-only. Recovery is hidden and refused by the OTP execution, direct native password actions are refused by the managed issuer action, and the customer mobile app does not initiate a password change. Staff/partner client behavior and existing credentials remain untouched. This does not reconfigure a realm or remove a credential from an account.

Before manual deployment, read back each actual customer client's exact browser flow: the required `charkhoone-otp-login-candidate` must be the only interactive login path (no password alternative, direct grants, or implicit flow); PKCE S256 and approved callback must be unchanged. Check issuer/API allowlists and actual customer web application callback independently of the preview-only Next `/login` page. Do not copy fixture settings or change staff flows. Real SMS/registration, panel entry, logout/relogin and physical mobile app acceptance remain destination tests. The CI provider artifact contains the exact rehearsed production JAR, manifest and checksums, never the CI probe. Stage it without overwriting the active provider; retain the current JAR and installation identity for rollback. Only the operator runs the explicitly approved deployment.
