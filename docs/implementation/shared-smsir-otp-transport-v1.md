# Shared SMS.ir verification transport — candidate

Owner-confirmed 2026-12-17: Charkhoone Web AND mobile app must use the same real OTP delivery and identity policy. SMS.ir template 814274, parameter CODE. No API key is stored here; rotate the key disclosed in chat and provision the replacement via protected server configuration. No Moon changes.

## This slice

Shared Application IOtpSmsTransport and Infrastructure SmsIrOtpTransport. Fixed HTTPS POST https://api.sms.ir/v1/send/verify with X-API-KEY header, canonical 09 mobile, configured template ID and exact CODE parameter. Explicit mode SmsIr and valid secret/template are required; otherwise unavailable. No public send endpoint, no client-held secret, no redirect, no automatic resend, no logging of request payload or raw response. Positive HTTP and provider status 1 plus positive messageId mean accepted by provider only, not delivered or verified. Uncertain/failure outcomes do not authorize login. Tests use synthetic local handlers; no actual billable message is sent. Reference: https://github.com/marsxx2/sms-ir-api/blob/main/docs/smsir-full.md (published API description mirror; real provider contract and delivery still require verification).

Server-only configuration keys (not active in this change): IdentityMessaging__Mode=SmsIr, IdentityMessaging__SmsIr__TemplateId=814274, IdentityMessaging__SmsIr__ApiKey from protected secret. No default real key or template in code, no automatic runtime activation, no database change.

## Next implementation gates

- One shared trusted Keycloak authentication flow for Web and mobile OIDC/PKCE, preserving the existing password login, issuer, user subject and client-specific session/callback boundaries. Do not send an API key to mobile or browser. No parallel token issuer.
- Define explicit OTP purpose binding, verified mobile uniqueness and onboarding, expiry, attempt/resend/rate limits, secure code generation and keyed storage, replay/concurrent consume handling and ambiguous-send policy. Account recovery must not bypass privileged-user authentication. No default policy numbers or unverified account linking.
- Integrate the server transport into the approved issuer challenge flow through an authenticated, narrowly scoped internal boundary. No raw send public endpoint. Validate actual ingress, delivery and negative cases with both Web and mobile; confirm actual secret management and rotate the exposed credential before live testing.
- User-owned password setup/change/recovery and role-scoped account provisioning remain separate work per unified-identity-login-policy-v1.md. No live SMS, credential changes, account creation, provider configuration, deployment or release approval in this slice.
