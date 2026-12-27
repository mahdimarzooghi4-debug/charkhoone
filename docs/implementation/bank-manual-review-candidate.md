# Manual bank review — signed portal correlation candidate

A real manual-review decision is made inside the authenticated portal, not by a fictional external bank API. This is separate from all payment, freeze, disbursement and ledger authority.

- Applicant explicitly confirms the current trusted lease / eligibility / exact selected legacy public 12-month plan summary. A verified real mapped bank key, exact activated manager and independent grant are required. No structured offer enters this legacy route.
- The authoritative funding admission persists the approval, then the manual adapter issues a durable non-PII random 128-bit CKMR reference under application and bank locks. Server HMAC binds approval, applicant, bank key, exact plan row/version, consent revision, eligibility cap and grade, exact manager nomination and a keyed scope digest of manager identity and verified phone, generation, timestamp and expiration. No applicant identity is rendered.
- The authenticated scoped queue exposes this reference; the manager explicitly confirms the decision against that exact value. The server independently verifies signature, scope, current consent, amount and live reference before writing a separately signed immutable decision. The portal-issued reference is not an asserted external bank transaction/reference, nor proof of money movement.
- References expire after seven days. The adapter may issue a new generation only for current valid approved submission with no decision, under the same ordered locks. Prior rows are retained; only the newest generation may be used. Revocation, changed consent, plan, manager or phone invalidates old reference. A database guard pins the first configured key; mismatch fails closed. Rotation requires reviewed migration retaining evidence and completed reconciliation, not merely replacing a secret.
- Exact signed decision retries are idempotent even after funding consumes approval. Changed decisions conflict. Scoped receipt GET authenticates immutable decision evidence; authorization revocation/change prevents old nominee readback. A receipt says only that the decision was recorded.
- The adapter only consumes valid signed evidence with exact current consent and active grant. Existing unbound legacy funding behavior is unchanged when binding mode is off. A bound legacy-public plan may enter review only with explicit `BankPlanAuthoring:BrokerageBindingEnabled` **and** `BankManualReview:BoundPlanReviewEnabled`, exact accepted contract/version/active relationship, existing signed reference and current grant. The signed manager decision and its exact application transition/allocation are applied together in the same authenticated API transaction; no worker is needed for this internal step. An approved application remains `FundingPending` and subsequent funding readback gives the explicit outcome `AwaitingDestinationAwareFunding`; a decline rejects the application. Neither branch can invoke the old fund freeze, create a new financial receipt or call a provider. Failure to apply rolls back the signed decision as well. Exact decision and pending allocation replay preserve the signed historical evidence without mutation. Revocation or invalid binding denies further processing. Customer summary and consent use the same gate. Structured-plan review remains unsupported. A separately implemented, verified destination-aware authority must perform any eventual transfer and confirmation.

## Deployment prerequisites / default-off

CentralPartnerDirectory:BanksEnabled, ManagerNominationsEnabled, independent BankManualReview:GrantAdministrationEnabled, BankManualReview:Enabled, BankManualReview:CorrelationEnabled, stable secret BankManualReview:CorrelationKey (canonical base64 of 32 cryptographically random bytes; never commit), and exact verified real BankManualReview:BankIds entries. No display-name match, placeholder central-directory: key, wildcard, or provider fallback. Reserved mapping remains manual when disabled. Independent verified current nomination, role, phone and grant are mandatory. API and reconciliation worker must use identical keys and mappings.

Migrations 20261226190000_AddBankManualReview and 20261227123000_AddBankManualReviewCorrelation; reviewed least-privilege deploy/bank-manual-review-grants.sql only. No production role, key, mapping or flag enabled here.

Web: CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED=true, CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN=https://char-khoone.ir, existing verified bank ingress + read capability and admin operational grant flag. The bank requests section shows action only after the scoped queue returns valid response. BFF requires exact HTTPS origin, explicit affirmation, exact form fields, trusted bearer and server readback. Portal uses whole toman; API canonical whole rial.

API GET /api/v1/partners/banks/{partnerId}/manual-review?page=1&pageSize=20, PUT /{approvalId}/decision with {revision,decision,approvedLoanRial,decisionReference,confirm:true}; exact signed value is required, not arbitrary text. Success DecisionRecorded. GET same decision path returns scoped immutable receipt, no payment claim. Existing independent admin grant routes preserved.

CI requires real PostgreSQL integration tests for exact admission, matching signed reference, expiry/renewal, wrong scope/phone, stale consent and amount, changed decision and terminal retries, key mismatch, default-off, and unavailable fund no false confirmation. No production integration or bank mapping asserted. No merge or deployment.

## Candidate release configuration (default off)

Review and mount `deploy/compose.bank-plan-authoring.yaml` and
`deploy/compose.bank-operational-capabilities.yaml` alongside the existing
bank ingress/read and partner management overlays only after independent
operator acceptance. `deploy/bank-capabilities.env.example` inventories
safe default-off values and blank placeholders. The API and any already
approved worker deployment must match binding, review, key and bank mapping.
Do not start a worker with this candidate simply to use the portal.
Pipe the fully rendered merged Compose config to
`scripts/release/verify-bank-runtime-wiring.py` via stdin
(`docker compose ... config --format json | python3 scripts/release/verify-bank-runtime-wiring.py`).
It validates wiring without displaying any credentials or calling external
systems. It rejects structured publication in this operational release
because downstream structured acceptance/funding is not implemented. This
check is not evidence that production grants, issuer, provider, or account
bindings are approved.
