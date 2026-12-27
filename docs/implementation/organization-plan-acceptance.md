# Organization plan acceptance — gated candidate

An organizational plan is not offered to a beneficiary merely because it was
published. The published plan version must be assigned to that organization,
the beneficiary must be independently verified against the organization roster,
and the organization must have an active acceptance of that exact version.
Public plans are unchanged. No acceptance performs payment, transfers funds,
posts a ledger item, approves credit, or proves that the organization has made a
payment. The downstream contract, funding and reconciliation workflows still
need their own authorized provider and policy.

## Scope and history

- An activated organization manager with an exact OIDC subject, verified bound
  mobile, current appointment, active organization read grant and independent
  acceptance grant can view and accept an exact assigned published version.
  The plan must contain complete typed conditions, including organization scope,
  and the UI presents those conditions before explicit acceptance.
- The organization share is an integer number of basis points: 0 means the
  tenant pays, 10000 means the organization pays, and a value from 1 to 9999
  means shared payment. The tenant share is its complement. No ambiguous
  decimal/floating-money amount is stored.
- Acceptance records are immutable. Revoke explicitly closes an acceptance for
  future cases; a new decision on the same version creates a new ID and never
  mutates the old record. Retired plan versions are not selectable. Revoking a
  manager's authority stops new decisions, not the organization's earlier
  decisions. An already bound contract must retain its captured acceptance ID
  and share; never derive it from a later active row.
- The helper `OrganizationPlanAcceptance.ReadActiveAsync(db, planVersionId,
  eligibleOrganizationIds, ct, lockForConsent:true)` locks an active acceptance
  and version within the caller's existing transaction; the caller must
  independently supply authenticated, verified eligible organization IDs and
  enforce any other plan/window/capacity/credit rules. Use the actual accepted
  organization if there is ambiguity, never pick one silently.

## Deployment boundaries (off by default)

Migration: `20261227122000_AddOrganizationPlanAcceptance` (after structured plan
version storage). Apply the reviewed least-privilege
`deploy/organization-plan-acceptance-grants.sql` once the schema is migrated.
Runtime prerequisites are existing scoped directory, nominations, provisioning,
read grant, published-plan version reads and row locks, plan allowance reads,
and audit insert. Do not grant unscoped financial or ledger writes.

API flags: `OrganizationPlanAcceptance__Enabled`,
`OrganizationPlanAcceptance__GrantAdministrationEnabled`.
Web flags: `CHARKHOONE_ORGANIZATION_PLAN_ACCEPTANCE_WEB_ENABLED`,
`CHARKHOONE_ORGANIZATION_PLAN_ACCEPTANCE_ORIGIN=https://char-khoone.ir`,
`CHARKHOONE_ADMIN_ORGANIZATION_PLAN_ACCEPTANCE_GRANTS_ENABLED`.
Existing organization ingress and read panel/admin people feature flags apply.

Admin can grant the capability to the current nominated manager through the
dedicated page `/admin/partners/organization-plan-acceptance?partner=<orgId>`.
The organization manager enters the exact plan acceptance page from the
existing bank plans section. The action is shown only when the independent
access read `requestOrganizationAcceptanceAccess` succeeds.

No production flags, account changes, provider setup, real money flows, merge,
or deployment are performed by this candidate.

The manager's published-plan page also has a separately authorized paged acceptance summary. It returns only exact current organization/version decisions and the accepted organization share (including a genuine zero share); null is no current acceptance. The web view validates the returned plan IDs against the exact displayed page. This is a decision-status projection, not credit approval, contractual allocation or a payment authorization.
