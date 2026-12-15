# Admin session live hotfix — operator-reported evidence

Date: 2026-12-15. PR #248 remains Draft/Open. Candidate source revision: `f0d778839e6b11131904c44c38260019ad6ce58f`. Main and the existing API revision: `75946e2fd862594fe4189d769ed183d2a3ff8693`.

## Authorization and scope

The operator explicitly authorized a scoped Web and Nginx hotfix, not a full release or PR merge. The operator reported building the candidate Web image locally after the classic Docker builder fallback (Buildx unavailable), backing up the previous image and private release configuration, validating Nginx syntax, entering maintenance, replacing Web, reloading the candidate Nginx configuration and leaving maintenance. The reported public post-deployment checks passed: homepage 200, API readiness 200, GET logout 405, POST without Origin 403, public sign_out 404. The deployment script targeted Web and Nginx only; no API, worker, Redis, Keycloak, database or Moon changes were intended. This is a mixed-component hotfix, not a full SHA-bound release or independently collected server attestation.

## Exact-session logout acceptance

The first live login attempt after the hotfix returned 403; proxy logs indicated missing/invalid CSRF cookie at callback. A fresh isolated browser subsequently signed in successfully. The operator reported a Restart login/re-authenticate English message before successful sign-in; the underlying cause and localization remain open.

The operator saved a private baseline of two Redis keys and two Keycloak admin-client sessions. A second isolated browser login produced exactly one new Redis key and exactly one new Keycloak session, with both baseline sets preserved. The operator clicked the new native POST logout button and reported correct behavior. A subsequent exact set comparison reported:

| Check | Result |
| --- | --- |
| Redis test session removed | True |
| Redis previous sessions preserved | True |
| Keycloak test session removed | True |
| Keycloak previous sessions preserved | True |
| Overall exact-session logout test | PASS |

This establishes operator-reported removal of the identified session from both stores while preserving the previous records. It does not establish access-token revocation before expiry, every logout failure mode, or absolute 24-hour duration. No raw session identifiers, cookies, credentials, or live subject identifiers are retained in Git.

## Remaining acceptance

- In the same logged-out browser, protected admin navigation must require authentication, and a fresh sign-in must not happen silently. Browser Back must not restore an operational authenticated view; separately test stale-cookie replay in a controlled environment.
- Verify initial login reliability, remaining English messages, refresh concurrency, actual absolute 24-hour limit, provider failure handling and sensitive URL log exposure.
- Verify an unrelated authenticated browser retains access. Clean up the private temporary session-comparison files and administrative CLI credentials once the relevant tests are finished; do not delete live Redis keys.
- Reconcile runtime configuration, verify theme/font provenance, scheduled dependency/image drift, and applicable Stage/QA/recovery/release gates. Mobile persistence and delegated user administration remain separate work.

CI at the deployed candidate revision: repository-governance 49505738810; container-images 49505738820; mobile-export-build 49505739017; ci 49505738957; supply-chain-evidence 49505738836; all success. Synthetic gateway evidence is distinct from operator-reported live evidence. This documentation commit does not change deployed component revisions, authorize additional deployment, or close release approval.

## Follow-up after exact-session acceptance

The operator subsequently reported that the browser Back/direct protected admin navigation after logout behaved correctly: no operational access without a new authentication. This is a browser navigation check, not a captured stale-cookie replay test.

Keycloak 26.7.3 upstream base login messages define `restartLoginTooltip=Restart login` and `reauthenticate=Please re-authenticate to continue`. The current custom template uses the former for the existing restart control and renders the provider message summary. The draft adds Persian values for both exact keys to all three existing Persian-branded bundles (including the English/default fallback), updates the source/runtime hash manifest and asserts the exact unique entries in the theme self-test. This follows the existing bundle language convention; it does not change templates, authentication flow, prompt, CSRF, PKCE, cookies, client attributes, or provider behavior. The restart control and re-authentication warning remain visible when appropriate. The cause of the earlier callback failure is not established by localization. The revised theme is a candidate only, not the current runtime theme; applying it requires explicit approval for a separate Keycloak theme deployment, backup and browser verification. The deployed Web/Nginx revision remains unchanged.

## Persian theme live hotfix — 2026-12-15

The operator explicitly authorized the separate theme-only deployment at source revision `711f2d160e6903fce99423f9efe720200e969404`. All five exact-head workflows passed (repository-governance 49511802537, container-images 49511802702, mobile-export-build 49511802698, ci 49511802571, supply-chain-evidence 49511802522). The operator reported successful pre-change full runtime verification, candidate source verification, private backup of the three message bundles, post-change verification of all 15 assets, targeted Keycloak restart and OIDC discovery readiness. The operator subsequently confirmed the requested browser login/logout check was correct. No independently captured screenshot of the translated reauthentication state was provided; translation-specific visual coverage is operator-reported, not independently attested. No further rollout or merge is authorized. The prior Web/Nginx revision and API revision remain distinct. The theme localization is not proof of resolution of the earlier intermittent callback CSRF issue. Font provenance, actual 24-hour limit, concurrency, provider-failure handling and sensitive logging remain open.
