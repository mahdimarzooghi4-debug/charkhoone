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
