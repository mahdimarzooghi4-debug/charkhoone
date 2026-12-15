# Unified identity and login policy — owner-approved product direction

Date: 2026-12-15. The product owner agreed to the proposed mobile/web login direction, inclusion of owners and tenants, and explicit forgotten-password and change-password capabilities. This product contract on a draft branch is not implemented authentication or release authorization.

## Identity and scope

- A person has one authoritative identity linked by a trusted OIDC subject to the internal user. Owner and tenant are resource relationships, not necessarily separate accounts or mutually exclusive roles. A person may be both, subject to independently validated relationships. No automatic account merging by phone or email.
- Include owners, tenants, bank staff, organization staff, brokerage staff, internal Charkhoone staff and administrators. Partner administrators act only within their approved organization and delegated permissions. No identity method creates a role, membership, resource ownership or financial authority.
- Owner and tenant access remains based on authoritative contract/resource relationships and applicable approved domain rules, not a role selected in the UI.
- Keep Keycloak as the common identity authority; separate web and mobile OIDC client/session contracts and preserve existing PKCE and backend authorization.

## Approved login experience

| Surface | User group | Method | Session direction |
| --- | --- | --- | --- |
| Mobile app | Owners and tenants | Mobile number + real one-time code (OTP); no password required | Persistent while valid, until explicit sign-out or security invalidation; automatic refresh |
| Web panel | Owners, tenants, bank/organization/brokerage staff, internal Charkhoone staff and administrators | User choice of mobile OTP or self-selected password | Up to 24 hours from authentication; short access token and transparent refresh |

Keep the approved five-minute access token and web session direction from the admin session contract. Actual absolute 24-hour enforcement is not yet demonstrated. Existing mobile local logout and token refresh code do not demonstrate provider-side logout, persistent production sessions or a working SMS flow.

## Credential lifecycle

The product owner requires users to choose their own passwords and to have both forgotten-password and change-password paths. The following security design is proposed for implementation and must be reconciled with supported Keycloak flows before activation.

- Initial password: verify access to the already registered mobile number using a real OTP, then allow the authenticated user to set a password privately. OTP-only users need not set a password.
- Forgotten password: provide a public recovery entry from the password login page. Send a one-time challenge to the verified registered number, not an arbitrary replacement number. Only after successful verification allow the user to enter and confirm a new password. Never disclose an old password. Do not reveal whether an account exists to unauthenticated callers.
- Change password: provide an authenticated account-security action. Require recent reauthentication using the current password or an approved OTP/step-up flow, then allow the user to enter and confirm a new password. An ordinary existing session alone does not authorize credential replacement.
- On successful recovery or password change, revoke other existing sessions/refresh grants as a proposed security baseline; recovery requires fresh authentication. Define and test exact current-session behavior, cross-device/provider revocation and any residual short-lived access-token window before release. Do not claim immediate invalidation of already-issued JWTs without evidence. Notify the user through an approved trusted channel when available, without sending credentials.
- Authorized operators create accounts and manage only approved access, not user passwords. Never expose passwords, OTPs, reset tokens or refresh tokens to operators, logs or partner administrators. Keycloak handles credential storage and verification; no duplicate application password database.
- OTP challenges must be single-use, purpose-bound, account-bound, short-lived, replay-resistant and rate-limited with attempt controls and non-enumerating responses. Exact expiry, resend/attempt limits, password strength policy, mandatory MFA/step-up triggers and provider delivery details require explicit configuration/approval; no invented numeric thresholds. A privileged user's OTP recovery must not bypass stronger authentication requirements.
- Loss of access to the registered number is a separate verified account recovery/phone-change process, not an unverified number replacement. Define that recovery contract separately. OTP proves access to a number, not Shahkar/national-ID ownership or financing eligibility. Preserve the existing phone-national-match-and-session-policy-v1.md gate: no national ID during login, authoritative phone/national match before the first applicable contract inquiry and binding financing submission.
- No fixed OTP, development mock, simulated SMS or fallback code in a live flow. SMS provider, credentials, trusted delivery, verified phone binding and production issuer flows must be supplied and tested before enabling. Existing password login is not to be disrupted by unconfigured OTP.

## Acceptance backlog

1. Reconcile real Keycloak user/verified-phone binding, provisioning and client flows; inspect official provider support and existing application authentication code.
2. Implement and test registration/initial credential setup, OTP login, web password login, password recovery and password change with the above boundaries. Include absent/unverified phone, expired/replayed/wrong-purpose code, repeated attempts, enumeration, account isolation, privilege retention and revocation tests.
3. Preserve owner/tenant access checks, organization-scoped membership and no privilege escalation independently of login method.
4. Integrate the real screens and mobile client only after backend/issuer contracts and provider readiness. Explicitly label unavailable flows; never promote preview fixtures to real accounts.
5. Apply normal contract, tests, code, Draft PR, CI, Code Review, Stage, QA, release approval and monitoring gates. No live SMS, user creation, credential changes, migration, merge or deployment authorized by this document.
