# Customer OTP compatibility candidate — operator review, not production release

Base: `fdd75f115c9ddb1199bef53d6eba9eee50c66889` (draft #283).
Previous OTP provider: `b46d1930fe9acae2be2ee97a91a535c67dcf1c78` (draft #287).
Do not replace #283 or the active production tree with #287: it is 77 commits behind
the production source. Only its changes to OTP/password and associated tests are
ported. The customer panel, contract, finance, loan and membership sources remain
on the production base.

## Incident analysis and limits

A successful identify is only a lookup. It neither proves the evidence route
accepted the active session nor authorizes issuance. A 403 at issue occurs before
SMS delivery when the issuer policy or resolver rejects a binding. Registration
reserve HTTP 200 does not guarantee a non-null reservation; completion requires
a new committed subject and the exact authenticated session. The source mismatch
itself does **not** prove the reported 403: the three backend identity files were
identical before this candidate. The original source denied any required actions;
a bound, roleless account with UPDATE_PASSWORD was therefore inadmissible. Removing
it manually did not resolve the reported 403. The second rejection reason is
not available in the supplied production logs.

This candidate preserves the deny conditions and records bounded static reason
codes in the internal Keycloak and API logs. No OTP, number, subject, token,
request body, session handle or configuration secret is logged. A legacy
UPDATE_PASSWORD-only state is permitted solely through the dedicated customer
phone login lane with full existing bridge checks, including the registry-backed
roleless provisioning proof. Only after valid OTP consumption and rechecking the
exact binding is the obsolete password/action removed for a strictly customer-only
or roleless account. Only the exact existing intrinsic Keycloak realm/account
roles (in the configured ID allowlist) additionally qualify; any other effective
role prevents credential migration. Other required actions remain fail-closed. No staff
password changes, role grants, or bulk migration. The old user is not deleted.

The role IDs are discovered from the configured application client, not from
production identifiers hardcoded into source or fixtures. Run
`python3 scripts/identity/customer-otp-production-admission.py --api <api-container> --keycloak <identity-container>`
locally on the operator host; its output is pass/fail only. It requires the
existing locally authenticated kcadm session. A failure is an admission blocker,
not authority to disable controls. Use the fixed reason codes in the logs to
isolate the observed 403 (e.g. reverse evidence status, role ID mismatch,
roleless provisioning proof, active session mismatch or bound subject mismatch).
Only an authorized real admission attempt can identify the production cause.

## Installation gates and fallback

* Pin Keycloak 26.7.3 and the exact candidate SHA across the diagnostics API and
  provider; do not install the candidate JAR alone and declare full incident closure.
  Existing production web code can remain at fdd75f11 if byte-for-byte unchanged.
* The provider contains the standalone Persian layout, CSS and approved local
  logo; staff theme path stays unchanged. Verify exact theme assets at runtime.
* No national ID in authentication; the existing downstream identity verification
  remains unchanged. Confirm no realm-wide profile action prompts for customer
  registration (do not change global staff profile constraints).
* Production must have separate customer web/mobile browser bindings with only
  the required OTP execution, PKCE S256, no direct or implicit grant; separate
  staff flow and service clients, exact audience/role/client policies and TLS.
* A Reserved registration is never converted to an account solely by a matching
  number; no guessed subject, auto-adoption, deletion or replay. If an earlier
  reservation was interrupted after creation, quarantine and review the exact
  reservation, challenge, issuer subject and binding. A separate controlled
  reconciliation procedure with operator approval is required if the original
  authentication session is no longer available. Never delete an existing account.
* Before release: take encrypted backup of OTP DB, Keycloak DB, active provider,
  active compose and runtime image identities. Keep the prior JAR/API image and
  exact compose flags. Install only after CI, stage and user approval, using the
  actual server's compose file list and local overrides. Verify the SHA256 of
  artifacts before staging. Do not copy fixture credentials/settings.
* Health checks: existing API /health/live and /health/ready, identity discovery,
  staff sign-in on its own client, actual customer registration then logout and
  sign-in using an approved test number, separate web/mobile device checks.
  Confirm the actual panel bootstrap and neither password nor national ID prompts.
* Rollback: stop rollout on first failed gate; restore the backed-up JAR and API
  image via the exact prior compose configuration, only restart the affected
  CharKhoone components under operator control, verify both health and prior
  staff login. Never revert unrelated web/finance code or restart Mah.
  Password removals after verified OTP are intentionally not restored via bulk
  database rollback; use supported account recovery under approved policy.
* No production connection, SMS, account mutation, merge or deployment performed
  by candidate preparation. Real SMS, actual 403 reason and physical device
  acceptance remain outstanding until evidenced.

## Artifact assembly
After all five standard PR workflows succeed **and** the exact branch push
CI, container image and Android-candidate runs succeed, download only the
artifacts whose recorded head SHA equals the candidate. PR merge-test SHA
artifacts are not equivalent. The provider includes its CSS and logo.
The exact-branch container workflow saves only the API image and a manifest
(the Worker and Web jobs are regression checks, not publication).
The Android candidate is a non-production-signed device test APK; do not
replace the existing published demo or a production signature.
Match the provider and API manifest candidate SHAs and confirm SHA256SUMS,
image identity, Keycloak version and the base fdd75f11. Existing web/worker
sources remain unchanged. Production admission and real SMS remain separate.

## Production read-only findings (2026-12-24)
The operator ran the verified first admission script. Realm, HTTPS issuer,
dedicated service client names, and phone/registration enablement passed.
The comparison of three client policies, both customer role allowlists,
and the actual customer role versus configured policies failed. The web
client failed the compound code/PKCE and dedicated-flow tests; the exact
production mobile client was absent. These are configuration-level blockers,
not an SMS provider failure. A login resolver rejects a customer role ID
mismatch or a role outside its allowlist **before** dispatching any SMS.
The granular script separates each condition; no changes have been applied.

### Proposed configuration repair, review before applying
1. Read the actual role `customer` from client `charkhoone-api` in the
   production `charkhoone` realm (do not copy a fixture ID or guess).
   Set the API `IdentityOtp__CustomerRoleId` to that exact role ID; set
   API `IdentityOtp__AllowedRoleIds` and SPI
   `CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS` to the same explicitly reviewed
   customer admission set. The customer role is mandatory; preserve only
   verified intrinsic ordinary roles, never add staff/admin roles to this list.
   Dedicated staff role/settings must remain unchanged.
2. Review the existing effective client sets before changing anything.
   Add exact `charkhoone-customer-web` and `charkhoone-mobile` to each
   matching API/SPI/evidence allowlist; preserve separately approved
   staff clients, do not wildcard or add a staging credential.
3. Create a dedicated browser flow containing only
   `charkhoone-otp-login-candidate` REQUIRED. Bind it to these two clients
   only. Do not edit the existing staff/admin realm browser flow. Require
   S256, authorization code, no direct password grant and no implicit grant.
   Keep the existing web callback and confidential secret. Create the absent
   mobile client separately as public, with exact app callback
   `charkhoone://auth/callback`, existing API audience mapper, no secret,
   the same isolated OTP browser flow, PKCE S256, and approved refresh settings.
   Do not grant the mobile client administrative roles or service account.
4. Use the actual compose sources and runtime env from the running deployment;
   do not replace the entire server repository or edit settings for Mah.
   Render both Compose configurations read-only, then stage the exact
   candidate artifacts and config diff for explicit approval. Rollout
   and restart remain operator-controlled. Re-run every granular check
   and verify genuine registration and subsequent OTP login.

## Customer entrance UX follow-up (2026-12-25)

- A valid customer phone submission renders a short automatic continuation instead of requiring a second tap to send the code. The actual SMS issue remains a separate, normal session-bound POST after the Keycloak identify transaction commits. The reverse evidence resource must see the committed session; issuing SMS in the identify transaction is not equivalent and is prohibited. Only the server-marked fresh customer start form may auto-submit, including syntactically valid but unknown numbers so the anonymous surface stays uniform; resend, a restored history entry, already-started or ambiguous issuance, staff flows and initial GETs must retain their existing safe behavior. Where JavaScript is unavailable the original form is an accessible manual fallback.
- Login and registration verification messages are instructions, not proof that an SMS was sent. The anonymous UI must not expose whether a number exists or whether admission/delivery succeeded. Provider throttling, subject/session binding, challenge replay resistance, customer-only password policy and staff/admin policies are unchanged.
- The mobile browser callback uses the already-reviewed 0bb871c5 native session boundary; visual updates do not replace the client, its PKCE/state, scope, signer, or server allowlists. The standalone customer theme uses the approved high-resolution brand mark and responsive compact mobile form.
- This visual/OTP package is not an authoritative property-contract workflow. The customer currently reads original Khodnevis PDF locally and may create an account-bound financing draft; the PDF is not linked or delivered to a bank. The approved operational design is for the assigned bank officer to perform the official Khodnevis check and record its evidence against the exact case. Build the private submission/assignment/review lane separately, with actual bank role and contract evidence checks. Never mark unofficial PDF data as verified or claim a case was sent when it was not.

### Verified mobile offline session follow-up

- Production received the SMS, completed OTP and returned to the native callback, then Keycloak rejected the authorization-code token exchange (`not_allowed`, offline access). The tested bound customer had no effective application or realm roles. No client-side PKCE workaround or weakened role admission is acceptable.
- Review the real realm `offline_access` role: exact ID, realm-owned, not a client role or composite, no children. The optional `IdentityOtp__CustomerOfflineAccessRoleId` and `CHARKHOONE_OTP_CUSTOMER_OFFLINE_ROLE_ID` must both match that ID, and the same exact ID must be added to each existing effective OTP role allowlist without removing or broadly adding other roles. Default absent is off. Native requests the reviewed optional client scope; only a verified mobile OTP session/provisioned binding can grant this intrinsic role. No realm default-role change.
- Before enabling, take a protected backup of the current role allowlists/configuration and direct/effective offline-role membership inventory (IDs only, no phone numbers or credentials). Apply the compatible API first and then the SPI/Keycloak-specific overlay, not a global realm change. If a rollback is necessary after any new grant, never blindly restore older roleless-only admission: it would deny those newly granted customers. Preserve compatibility or review and revoke only the newly granted offline access and corresponding mobile sessions before reverting. Do not remove any pre-existing role grants.
- Physical-device acceptance requires actual OTP, callback, signed token exchange, authenticated dashboard, persistence across closing/reopening app, refresh after access-token expiry, explicit logout revocation and new OTP on next sign-in; keep web and staff login unaffected. No claim of production success until device test.
