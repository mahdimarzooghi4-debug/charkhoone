# Unified acceptance release handoff — 2026-12-27

**Preparation only; not release approval or live evidence.** The currently observed Charkhoone release was
`4ad3b91c651fbabf22bbbe27e9cb50c6f87457bf`, application migration history count 60.
That is the only reviewed live baseline for this handoff. Reconfirm it before any later promotion.
The final candidate is intentionally not hard-coded. User approval is required before merge or production
deployment; no work in this handoff authorizes a transfer, provider/employee role activation, service
restart, migration, secret/config change, or operation on Mah.

## 1. Freeze and generate exact-SHA source manifest

Run on a clean non-production checkout with the final reviewed candidate and baseline Git objects present.
The script reads local Git objects and supplied local evidence files only; it does not fetch, use SSH,
connect to a database, inspect production, write to the checkout, build an image or mutate permissions.

```sh
FINAL_SHA="$(git rev-parse HEAD)"
python3 scripts/release/acceptance-release-manifest.py --candidate "$FINAL_SHA" > acceptance-source.json
```

Use the same full SHA throughout. The manifest checks ancestry, the original 60 migration source files
(including generated Designer files, if applicable), exact ordered migration IDs, and the appended delta
with content SHA-256. It lists changed narrow grant files with SHA-256 and independently inventories all
existing grant files (the inventory is **not** an apply list). It flags obvious broad/forbidden grant
statements, lists changed release inputs and recognizable configuration key names without values, and
never claims runtime readiness from static source. New future migration or grant files at the exact
supplied SHA appear automatically. A changed final SHA invalidates the previous manifest and CI evidence;
regenerate them. A candidate behind or divergent from the deployed baseline, historical migration
rewrite, insertion before an applied ID, or missing required consent grant file is a stop.

Review the dynamic migration delta in increasing order. At the combined 051e184 reference the eight
additional migrations were:

| ID suffix | Purpose / rollback boundary |
|---|---|
| 140000 | Scoped brokerage employee provisioning category; preserve existing records. |
| 141000 | Beneficiary names, nullable for legacy roster; cannot discard evidence. |
| 142000 | Purpose-separated mobile digest and masked suffix, nullable for legacy roster. |
| 143100 | Explicit account consent history, exact roster/user and expiry; no global lookup. |
| 144500 | Approved bank-plan brokerage identity; immutable published/captured destination. |
| 145000 | Brokerage employee exact capabilities and issuer-role evidence. |
| 145500 | Durable payment reservation with canonical external transaction/journal/outbox pointers; disabled. |
| 146000 | Verified provider-account registry/binding evidence; disabled. |

The separately integrated 144700 case-plan consent migration adds immutable exact organization/plan/
application/payer-split evidence; it belongs between 144500 and 145000. The final count is determined
from the exact target, not this illustrative table (60 + nine at the above state, subject to later
commits). A down migration deliberately refuses to erase persisted introduction, consent, role, binding,
or financial evidence. After such records exist, do not attempt destructive downgrade; retain them,
quiesce processing and follow reviewed compatibility rollback or forward-fix/restore strategy.

### Required workflow evidence

Five exact successful runs are needed: `ci`, `container-images`, `mobile-export-build`,
`repository-governance`, `supply-chain-evidence`. Current feature-branch triggers automatically cover
CI/mobile; container/governance/supply-chain do **not** all trigger on this branch and are separately
workflow-dispatchable. Running them requires reviewed exact branch access. PR synthetic merge SHA,
older successful commit, or a green subset is not proof for this exact candidate. Existing main-promotion
rules still require exact `main` **push** runs; a candidate branch dispatch is development evidence only.
The old `charkhoone-dedicated-server-release-bundle.yml` is pinned to 3817da7, with old evidence IDs
and an SSH preflight that expects a running Worker. **Do not dispatch that workflow for this release**;
a reviewed exact-SHA bundle and preflight must be regenerated, preserving its checks without requiring
a worker that is intentionally absent. No registry push is evidence of a production installation.

Save non-secret REST run metadata locally if available, then verify without any network access from
the script. For example, on an authorized GitHub CLI session (not the live VPS):

```sh
gh api --paginate "repos/mahdimarzooghi4-debug/charkhoone/actions/runs?head_sha=$FINAL_SHA&per_page=100" \
  --jq '.workflow_runs[]' | jq -s '.' > exact-workflows.json
python3 scripts/release/acceptance-release-manifest.py --candidate "$FINAL_SHA" \
  --ci-runs exact-workflows.json --ci-branch '<exact-candidate-branch>' --require-ci > acceptance-ci.json
```

The verifier selects the latest eligible exact run for each named workflow, rejects stale SHA/foreign
repo/PR merge evidence, and distinguishes draft evidence from main push. It does not authenticate a
manually fabricated local JSON file; use actual GitHub results and preserve artifact IDs/digests.
Inspect CI Test, real PostgreSQL nine-scenario cohort, idempotent migration SQL, runtime privilege
negative checks, clean backup/restore smoke, dependency pins, container non-root/revision labels
and readiness, supply-chain evidence and governance. Neither synthetic provider test fixtures nor
container startup are actual external integration acceptance.

## 2. Backups and read-only preflight — dedicated Charkhoone only

The observed service inventory used Compose project `charkhoone-release`, Nginx routing
through the existing gateway, app images API/web at exact 4ad3b91c, and Worker absent. Actual deploy
uses `/opt/charkhoone` runtime configuration plus existing reviewed overlays, not a replacement sample
compose. Do not print or copy runtime environment values, Keycloak client secrets, SMS keys, cookies,
connection strings or existing HMAC keys. Compare only explicit non-secret flag names/states and hashes.
Do not touch Mah's containers, realm, database, gateway or shared network settings.

Reconfirm the exact names/identity with the operator and allowlisted Charkhoone resources; stop on mismatch:

* App database: container `charkhoone-postgres`, database `charkhoone`.
* OTP database: same application PostgreSQL instance, database `charkhoone_otp`.
* Identity container: `charkhoone-identity-keycloak-1`; its dedicated PostgreSQL is
  `charkhoone-identity-identity-db-1`, database `keycloak`, network
  `charkhoone-identity-backplane`, hostname `identity-db:5432`. **It is not** the application
  PostgreSQL and must not be backed up there. Earlier preflight stopped on this exact mistake.
  Do not use `moon-platform-keycloak-db-1`, any Mah database, or raw DNS name alone to infer identity.
* Core service containers: `charkhoone-release-api-1`, `charkhoone-release-web-1`,
  `charkhoone-release-nginx-1`. Bank/brokerage/organization/customer auth proxies and dedicated
  Keycloak network already exist; preserve them. Known orphan-container compose warnings are not
  permission to remove anything. Do not use `--remove-orphans`, `down`, `prune`, volume deletion,
  blanket role reconciliation, or start unrelated services.
* Live release required Nginx `client_max_body_size 2200k` for authorized receipt upload (binary
  up to 2 MB plus multipart overhead); keep the existing reviewed effective config and
  `nginx -t` before an approved reload. The repo base nginx template does not represent every active
  VPS overlay. Reconfirm auth route precedence and upload limit in the effective dedicated config.
* Worker on the last release reported `WORKER_ABSENT_NOT_CREATED`. The new artifact may package a Worker
  image, but do not create/start it, open a finance worker flag or assume RabbitMQ is usable.
  Leave the actual participant-facing API and web rollout separated from worker authorization.

Before any approved migration, snapshot/prove exact checkout and image revision labels, existing
Compose project/service labels, mount ownership/release inputs, database and migration/runtime
identity, free space, app/OTP/identity health, and current migration history. Existing tools
`scripts/database/verify-target-identity.sh` and `staging-rehearsal.sh` bind Npgsql and psql with a
same-database advisory-lock proof and separate migration/runtime roles on an independently confirmed
staging target. The staging rehearsal **mutates its staging database**, so it must not be run against
production or a Mah target. CI's `ci-backup-restore.sh` has fixed disposable names and is not a live
backup/restore tool. The earlier VPS release bundle's `release.py` was a separately delivered
operator package, not the repository's current source; do not blindly rerun or patch its checksum.

Obtain explicit authorization and coordinated, securely stored logical/custom-format backups of
**each** app, OTP and dedicated identity DB, plus current protected configuration, image digests,
gateway/Nginx routing and Keycloak theme/SPI artifact. Record backup SHA-256 and `pg_restore -l`
without exposing schema/data or credential contents. For a consistent cut, quiesce only approved
Charkhoone writers; no Mah downtime. Demonstrate restore on a new disposable copy, not over live
data. Preserve existing role/object ownership and ACLs in the real recovery plan; a CI restore with
`--no-owner --no-acl` does not prove production privilege recovery. Verify a migration Npgsql/psql
connection resolves to the same approved app DB and migration identity, not merely the same server.
Do not run `migrate.sh` until the separate backup/restore, exact plan and explicit production gates
are satisfied. App startup must not migrate the DB.

Capture exact ordered IDs from the confirmed Charkhoone **app** DB using a secure existing read
connection (one ID per line, no header); do not use command-line secrets or print them:

```sh
psql -X -qAt -v ON_ERROR_STOP=1 \
  -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"' > applied-before.txt
# Separate approved connection as the *exact* application runtime role:
psql -X -qAt -F $'\t' -v ON_ERROR_STOP=1 \
  -f scripts/database/runtime-role-audit.sql > runtime-role-before.tsv
python3 scripts/release/acceptance-release-manifest.py --candidate "$FINAL_SHA" \
  --phase before --applied-history applied-before.txt --runtime-role-audit runtime-role-before.tsv \
  --require-history --require-privileges > acceptance-before.json
```

The above examples assume operator-selected authorized connection environment or pg_service; they
do not select a database or authorize any command against a real host. The offline verifier checks
the *exact* IDs rather than a count. An unexpected live history, runtime role equal to owner/migration
role, runtime-role violations, missing backup or wrong target is a hard stop.

## 3. Reviewed migration, runtime grants and disabled integrations

Generate idempotent SQL for exact final code via existing
`scripts/database/generate-idempotent-sql.sh` and the staged migration tooling. On the isolated
restored app copy, prove history before equals the manifest's baseline and history after equals
the exact candidate list, constraints hold, financial integrity and representative query checks
pass. Test existing enrollment rows (no silent overwrite; exact completion consent only), historical
plan/contract destination stability, rollback guard refusal. No new identity/OTP schema is inferred
from application history. Review each final client/SPIs and identity migration independently in the
dedicated identity rehearsal.

Apply individually reviewed, narrow grant SQL **as distinct app migration/DB owner**, after schema
migration and prior to restarting API/web; use the exact existing runtime role, not PostgreSQL
superuser or owner. Avoid blanket GRANT ALL, schema/DDL rights, default-privilege expansion, trigger,
truncate, delete or generic read of unrelated identities/accounts. The manifest's list of changed
files must be regenerated at final SHA. At this stage:

| Grant file | Why / what is explicitly not granted |
|---|---|
| `deploy/brokerage-initial-activation-grants.sql` | Persisted missing live activation rights, exact SELECT plus six INSERT columns and State/ResolvedAtUtc UPDATE only. No DELETE. |
| `deploy/organization-panel-read-grants.sql` | Persisted missing live `bank_loan_plan_organizations` SELECT; no broad plan access. |
| `deploy/organization-beneficiary-roster-grants.sql` | One-time legacy completion name/mobile fields and consent history; no mutation of national digest, creator, org or consent binding. |
| `deploy/bank-plan-authoring-grants.sql` | Exact bank–brokerage metadata, immutable published/accepted binding rows. No transfer/custody approval. |
| `deploy/brokerage-employee-capabilities-grants.sql` | Exact capability/role issuance evidence, narrowly revocable. This is not permission to write a Keycloak role or authorize money movement. |
| `deploy/organization-case-plan-consent-grants.sql` | **Mandatory on final schema even while new consent capture flag is off:** public plan selection checks active case consent. SELECT, INSERT, only WithdrawnAtUtc UPDATE; no broad UPDATE or DELETE. |

Existing baseline grants such as scoped staff provisioning, organization plan acceptance, financial
admin and documentary grants must already be correct, not reapplied wholesale. Use actual API role
checks; this rollout does not approve new payment runtime rights. New reservation and provider
payment registry/binding tables (145500/146000) explicitly grant **no** application runtime access.
No provider account data or approvals should be created in the release.

After migration and individually reviewed grants, repeat the exact history query and runtime role
audit, and run the new read-only post-grant audit from the confirmed application runtime connection:

```sh
psql -X -qAt -v ON_ERROR_STOP=1 \
  -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"' > applied-after.txt
psql -X -qAt -F $'\t' -v ON_ERROR_STOP=1 \
  -f scripts/database/runtime-role-audit.sql > runtime-role-after.tsv
psql -X -qAt -F $'\t' -v ON_ERROR_STOP=1 \
  -f scripts/database/acceptance-release-grants-audit.sql > acceptance-grants-after.tsv
python3 scripts/release/acceptance-release-manifest.py --candidate "$FINAL_SHA" \
  --phase after --applied-history applied-after.txt --runtime-role-audit runtime-role-after.tsv \
  --grant-audit acceptance-grants-after.tsv --require-history --require-privileges > acceptance-after.json
```

All six grant violation counts and all 13 runtime role audit counts must be zero. The separate
`case_consent_present` marker is *not* a violation: it must be 1 if the final migration history
contains 144700 (the final verifier checks this), otherwise 0 for the earlier candidate. The case
table is then checked for required read/insert, exact withdrawal update only, and no other
column/table update or delete. The audit is read-only (metadata only) and does not replace runtime
endpoint tests, review of actual privileges on preexisting tables, or an effective owner/DDL audit.
Missing privilege fails shut; do not broaden access to silence an audit. The CI-only companion
uses a disposable role and tests both positive and deliberate forbidden-privilege cases against
CI PostgreSQL, never the production host.

### Flags and provider gates — do not enable everything

Preserve verified existing live manager/OTP/read/receipt scopes; record named flag differences from
approved active configuration without exposing values. New code is default-off where applicable.
Only enable a particular new user-facing feature after exact API/ingress/token/DB-role grant tests
and explicit user-approved rollout. No payment-capability activation is included.

* Bank/organization manager-delegated lifecycle: API
  `CentralAccountProvisioning__DelegatedStaffLifecycleEnabled` and web
  `CHARKHOONE_DELEGATED_STAFF_LIFECYCLE_WEB_ENABLED`; existing partner staff, activation,
  delegated nomination, verified phone and exact HTTPS origin prerequisites apply.
  This is disabled-account preparation, confirmed activation and exact local nomination, not
  proof of operational employee role/ingress.
* Brokerage staff preparation:
  `CentralAccountProvisioning__BrokerageStaffPreparationEnabled` and
  `CHARKHOONE_BROKERAGE_STAFF_PROVISIONING_WEB_ENABLED`, existing staff/activation/binding scope.
  Employee workspace/role agreement grant:
  `BrokerageStaff__EmployeePortalEnabled`, `IdentityOtp__BrokerageEmployeePhoneClaimsEnabled`,
  issuer `CHARKHOONE_OTP_BROKERAGE_EMPLOYEE_PHONE_CLAIMS_ENABLED`,
  web `CHARKHOONE_BROKERAGE_EMPLOYEE_WEB_ENABLED`,
  `BrokerageStaff__EmployeeAgreementReadEnabled` and web
  `CHARKHOONE_BROKERAGE_EMPLOYEE_AGREEMENTS_WEB_ENABLED` as independently reviewed.
  Issuer role assignment and OAuth ingress require exact existing distinct employee role,
  authorized provider capability and actual negative tests. Prior service-account 403 is not a
  reason to add broad manage-clients/realm-admin or give manager role to employees. Do not enable
  provider role issuance unless the actual narrow issuer operation and revocation are proven.
* Org beneficiary account consent:
  `OrganizationBeneficiaryRoster__AccountConsentEnabled`; existing roster and customer OTP ingress.
  Existing HMAC must remain the exact deployed non-secret-key identity; never rotate or reveal it.
  Only customer-initiated consent after exact verified identity is linked. No arbitrary account
  existence lookup, no inferred case or financial access.
* Org case-plan consent: `OrganizationPlanAcceptance__CustomerConsentEnabled` (default off),
  plus existing structured publication, organization acceptance, account consent and identity match,
  as documented in `docs/implementation/organization-case-plan-consent.md`. This is an exact
  immutable case request in `AwaitingStructuredProcessing`, not canonical selected plan, approved
  credit, contract, computed monetary share or actual payment.
  Even capture disabled requires its runtime table read noted above.
* Bank plan brokerage metadata:
  `BankPlanAuthoring__BrokerageRelationshipAdministrationEnabled`,
  `BankPlanAuthoring__BrokerageBindingEnabled` and
  `CHARKHOONE_ADMIN_BANK_PLAN_BROKERAGE_RELATIONSHIPS_ENABLED`; exact central approval plus current
  bank manager's own authoring grant. Structured publication remains independently gated. When
  binding enforced, legacy unbound plans cannot fund through the old generic adapter; do not enable
  merely to see a button. Never backfill by name or alter historical destinations.
* Keep `ApprovedPayments__VerifiedAccountBindingsEnabled=false`,
  `FinancialReconciliation__Enabled=false` / `CHARKHOONE_FINANCIAL_RECONCILIATION_ENABLED=false`
  and all unapproved external adapter execution, membership usage and actual gateway/checkout flags
  disabled. No approved production authority, finalizer, provider/account binding, secure provider
  alias resolver, source/destination legal custody evidence, or real idempotent transfer/merchant
  contract. Separate principal and platform revenue. A receipt/evidence is *pending review* only,
  browser return never proves payment, and neither provider success nor funds may be fabricated.
  Keep worker absent unless a separate authorized operational activation plan is approved.
* The actual issuer SPI mapper changed. Rehearse and review the exact CI-produced OTP SPI artifact
  in dedicated CharKhoone realm/OTP environment before any separate identity update; ensure no
  Mah realm/identity database or shared identity network is modified. No raw provider token or
  elevated account permission changes in this bundle.

## 4. Artifact/build and authenticated acceptance before rollout

Freeze release artifact after final exact SHA approval. Existing container workflow builds API,
Worker and Web once per candidate and checks non-root runtime and OCI revision; preserve immutable
image digests/checksum manifest, CI evidence zip + hashes and exact migration SQL. Rebuilding a tag
is not proof the original tested image was identical. If assembling a reviewed dedicated-server
bundle, verify artifact SHA and contents against the exact approved version. No old SHA or older
APK/package can be reused as an exact final candidate. Preserve existing approved config and
provider-specific overlays; validate compose only without printing rendered secrets
(`docker compose ... config --quiet`), and do not run unscoped compose up/down. Promote only
explicit API/web services, identity/proxy changes separately gated and scoped; no worker.

Staging, using real approved representative fixtures and independently authorized roles:

- Anonymous homepage returns 200. Protected `/admin`, `/user/home`, `/partner/bank`,
  `/partner/brokerage`, `/partner/organization` redirect to their exact own login or deny;
  verify no cross-role session leakage, no trusted token/header injection, no internal upstream
  exposed. `/health/live`, `/health/ready` (record real provider/infra availability; do not claim
  business readiness from liveness alone), exact release identity header and API/web image SHA.
- Real manager login, own institution, scoped menu and direct authorized landing; wrong password,
  unverified phone, inactive session, other institution and wrong realm deny. Existing manager grant
  controlled first entry succeeds without redundant UI; no auto-activation without prior grant.
- Actual bank/brokerage/organization employee onboarding verifies personal mobile and password,
  activates exact scoped account and lists role; operation rights are independent. Test viewer,
  operations, missing provider role, incorrect/revoked grant, disabled membership, cross-scope
  and stale cookie/token. Employees cannot administer roles or perform unauthorized financial
  operations. Report any provider/ingress blockers distinctly.
- Admin users show human-readable role; directory, reports and management actions recheck auth.
  User/manager/worker endpoints with forged scope/headers or staff lacking authority fail closed.
- Org roster single/bulk CSV or pasted Excel input, mandatory names/mobile on new rows, exact
  in-place completion of the existing legacy national-only row, invalid/duplicate inputs fail
  atomically; masked export and account status only after customer explicitly consents using exact
  verified phone/national ID. Revocation / profile change removes verified display; no global
  membership lookup. No arbitrary raw mobile/national ID in Excel or logs.
- Bank plan relationship authorized for one exact active brokerage, reject foreign/inactive/
  revoked/stale version; historically accepted contract keeps exact brokerage and payer split.
  No old plan backfill, no false settled state, verify unsupported provider routes stay blocked.
- Excel reports from all authorized panels use persisted exact scoped full snapshot, masked IDs,
  correct Persian labels and dates, numeric whole-rial/precise money, non-formula strings; test
  wrong role/partner/revocation/preview, oversize returns explicit refusal not truncated data.
  Documentary evidence remains PendingReconciliation; no actual provider payment claimed.
- Existing approved customer web/native login, OTP, calculator, contracts and reports unaffected.
  Exact device-test APK must be regenerated on final SHA via `android-otp-candidate` (manual
  dispatch if not an automatic trigger); compare APK checksum, exact package/signing hash to
  approved SMS.ir template 955521. Earlier observed candidate hash was HylOKEf8Gjg, not proof for a
  new signature. Test actual SMS Retriever on device (do not ask or record OTP); test fallback/manual
  entry, wrong sender/hash, expiry/replay, no broad SMS permissions. Signed link/package publication
  only after review. The OTP APK is device-test artifact, not production-signed marketplace release.
- Check visual actual layouts at desktop and mobile widths: all panel sidebars consistent, settings
  glyph, exact role label, خروج از حساب, RTL and Persian digits, correctly aligned checkbox labels,
  organization header/overview and nested staff pages. Export links accessible and action status
  honest. No Render or Mah changes (user retains Render management).

When all applicable staging gates are documented and the user explicitly approves the **exact**
single release, preserve rollback image labels/config/backup and perform guarded deployment on
dedicated Charkhoone only. Repeat the actual authorized acceptance checks afterwards. If any gate
fails, stop and keep previous safe runtime or approved forward-fix/rollback strategy; don't infer
financial success or bypass a gate. Final code-ready, CI-verified, stage-verified, production-live,
provider-operation-ready and actual-money-verified are distinct states.
