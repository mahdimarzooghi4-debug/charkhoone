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
or roleless account. Other actions or mixed roles remain fail-closed. No staff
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
