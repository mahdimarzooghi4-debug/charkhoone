# Brokerage initial activation and unified panel navigation

The live initial-password proof and central binding were verified. The exact
manager role was assigned by the authorized operator, but the narrowly scoped
Keycloak administration service received HTTP 403 for both the application
client lookup and explicit client-role lookup. Do not grant realm-wide
view-clients or manage-clients to work around this; the installed Keycloak
version can expose confidential client metadata through overly broad reads.

The candidate reuses the already isolated OTP issuer evidence service,
requires its exact realm, service account, authorized party and audience, and
exposes only the named brokerage manager role state for an enabled, eligible
subject. No account or role mutation, credential details, financial grant or
session issuance takes place. Existing local exact prepared nomination,
verified-phone, broker membership and explicit activation checks remain
authoritative. With the new opt-in enabled, missing, denied or mismatched
evidence returns unavailable with no fallback to privileged admin REST reads.

Both flags are default off:
* API: IdentityOtp__BrokerageRoleEvidenceEnabled=true, requires existing
  IdentityOtp registration and staff-initial-password isolated reverse service.
* Keycloak: CHARKHOONE_OTP_BROKERAGE_ROLE_EVIDENCE_ENABLED=true, requires
  existing staff activation and exact brokerage staff client; new provider JAR
  is required and must be checksum-verified.
* Keep Keycloak realm-management role assignments unchanged. Existing activated
  brokerage manager still needs explicit initial activation authorization and
  holder confirmation. Do not grant unrelated staff or financial permissions.

The protected bank, brokerage and organization navigation adopts the admin
sidebar layout without changing routes or authorization. Admin follow-up and
partner-management pages render clear next-action buttons, including a
disabled initial authorization where exact evidence is unavailable, and group
separate permissions. No new role grant is implied by these visual changes.

Live testing remains necessary on the exact new candidate after explicit
approval; only synthetic CI is claimed before deployment.
