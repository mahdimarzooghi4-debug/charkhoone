# Bank read-only summary candidate — default off, no release authority

The product decision retains existing partner panels. Existing bank manager nomination
and staff-nomination delegation grant no financial, lending or operational access.
Historical /bank/* design-preview routes are available solely in local development with explicit CHARKHOONE_BANK_PREVIEW_ENABLED=true; every production path redirects to the protected bank selector, even without the ingress overlay. No sample records are rendered in production. Retain local preview warnings. This candidate introduces separate,
protected routes using the existing bank shell at /partner/bank/{partnerId}/summary,
 /requests, /plans, /receive-pay, and /settings (all under the same prefix).
The existing /staff authority remains entirely independent. /partner/bank is the selector, derived only from exact current explicit grants and activated central provisioning.

## Authorization
Separate administrative flag BankReadSummary:GrantAdministrationEnabled=false,
runtime flag BankReadSummary:RuntimeEnabled=false, and server-side web flag
CHARKHOONE_BANK_READ_WEB_ENABLED=false. Both API flags also require existing
CentralPartnerDirectory:BanksEnabled and ManagerNominationsEnabled.
No flag enables any provider, staff or payment capability. A separately approved
request-reference capability requires independent flags BankReadSummary:RequestGrantAdministrationEnabled,
BankReadSummary:RequestReferencesRuntimeEnabled, and CHARKHOONE_BANK_REQUEST_REFERENCES_WEB_ENABLED,
all default off. It ALSO requires an active summary grant to read.
CHARKHOONE_BANK_WEB_INGRESS_ENABLED defaults off; when on the server accepts only
the gateway-issued X-Forwarded-Access-Token, with no Authorization fallback.
The only HTTP production origin permitted is exactly http://api:8080 and only with
that explicit ingress flag on the reviewed private Docker network. Other origins
must use HTTPS (loopback HTTP in development only); no user info, path, query or redirect.
The logout link appears only in explicit real ingress mode.

Only mapped platform admins can PUT (empty body), GET, or POST (empty body) to
revoke at:
 /api/v1/admin/banks/{partnerId}/manager-nominations/{nominationId}/read-summary-grant
(revocation suffix /revoke). A second independent grant endpoint uses the same path prefix with
/request-reference-grant instead of /read-summary-grant. One immutable grant per
capability per active bank manager nomination. No self-grant; the exact current mapped subject and directory BankId
are pinned. Retrying an identical active grant is idempotent; revocation or
nomination cancellation is terminal. A new nomination and explicit grant are
required for a replacement. Changes are audited in the same DB transaction.
Staff roster delegation alone is insufficient. No bulk or automatic grants,
no new provider role, no account creation, no delegating this grant.

Read GET /api/v1/partners/banks/{partnerId}/read-summary?page=1&pageSize=20
requires a signed exact bank-staff role, verified-phone claims, mapped subject,
same active nomination, same pinned canonical subject and exact BankId, positive
current central_account_provisioning bank-manager record matching the bank UUID
and mapping, created + activated state, no conflicting/unknown evidence, and
exact canonical expected mobile from verified issuer claim. Legacy nomination
without positive provisioning cannot authorize this draft. Unrevoked read-summary
grant is checked under the same partner lock used for cancellation
and revocation. A foreign/private bank returns 404. Missing required claims
return 403. No bearer in rendered HTML. The API flag is independent of the
admin grant management flag. Do not infer legal partner status, provider identity
or actual issuer mapping from successful technical fixture tests.

## Read scope
Return at most 25 exact persisted BankLoanPlanVersion rows, ordered by immutable
plan id/version. The bank association is the exact directory BankId, not a name,
provider, substring, or plan ID alone. Group only applications whose exact
BankLoanPlanId and BankLoanPlanVersion match one of those rows, by actual
application workflow status. Show counts for that page, not a guessed whole-bank
total. A selected plan is not proof of bank intake, bank approval or payment.
The summary has no app/contract identifiers. Separately, GET
/api/v1/partners/banks/{partnerId}/request-references?page=1&pageSize=20 exposes
only application reference, exact plan id/version/title, creation timestamp and
persisted workflow status for BankApprovalPending, FundingPending and
ApprovedFunded. Early-stage, rejected, indeterminate and unknown-version rows
are excluded. No customer names, identity/phone, documents, external references,
rates calculated from text, requested amounts, financial balance or payment history.
The accessible selector GET /api/v1/partners/banks/accessible discovers only
this subject's explicit summary grant joined to exact current provisioning, locks
the candidate bank and revalidates the grant; at most one bank is returned under
current central provisioning uniqueness; ambiguous candidates fail closed. Organizational plan metadata is visible only for owned rows;
no organization roster or beneficiary disclosures.

New grant table and indexes are additive. The explicit DB grant file is not
applied by the candidate; existing directory lock, exact plan/application reads,
and audit write privileges must be checked by the database operator separately.
Web renders only validated exact partner response using the existing safe HTTPS
server-side API transport contract with no-store and no redirects. No preview
fallback. Runtime/offline/denied paths render no bank data.

## Remaining approval gates
The central owner must approve this draft as a read-summary capability and
independently validate the legal bank binding and production signed role/phone
claims, exact trusted ingress, revocation, constrained DB privileges, UI design,
and API+PostgreSQL tests before enabling. A bank-oriented manager/employee
appointment and granular operational/financial permissions beyond this grant,
customer consent and data-sharing authority, official Khodnevis evidence,
individual request review, plan mutations, payout/settlement, external bank
funding and real sign-out/ingress need their own reviewed contracts. The candidate
does not activate or change the current production server, billing, fund,
credentials or provider settings.

## Rehearsal
The dedicated .NET 10 integration test passed against isolated PostgreSQL 18.7:
all migrations; explicit separate grants; mapped and activated manager scope;
roleless and incorrect-phone denial; same plan ID but foreign case-sensitive
bank/version and unresolved version excluded; only the three allowed workflow
states in references; selector before/after grants; summary and reference
revocation; cancellation and audit. Synthetic fixture only, no external bank
or production service. Web typecheck and five parser/transport tests pass.
The protected bank home reuses the original Figma shell, pending-request table
and three shortcut cards; an unavailable amount is never rendered as zero.
Local Next SSR loopback proof also passed selector and all five scoped pages,
original pending table/three shortcuts with real reference fixture, explicit
unavailable amount, forwarded-token-only ingress path (no Authorization fallback),
logout link, denied/no-token and foreign partner 404. This is not live ingress proof.
