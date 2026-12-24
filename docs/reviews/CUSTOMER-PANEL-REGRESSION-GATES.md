# Customer panel hardening — automated regression gates

## Baseline
The preceding branch HEAD `052dc4a` passed five GitHub workflows. This
package does not add a page, a payment action, or a new financial policy.

## Enforced repository invariants
The existing CI-executed web user-panel verifier now checks that an explicitly
malformed selected contract ID cannot be downgraded into the unfiltered
financial-history view. It also checks that the owner/tenant evidence cards
remain wired and that the backend keeps contract ownership, REPEATABLE READ
snapshot semantics and external Unknown reconciliation.

The existing mobile runtime verifier now checks that malformed contract
selection fails closed, that the authenticated account activation gates the
financial read, and that funding, normal settlement, lifecycle and monthly
progress remain wired. The selected contract ID must still reach the API
request; no client-only filter is sufficient.

These are static repository regression gates, **not** a substitute for real
PostgreSQL integration tests, independent code review, Figma reconciliation,
device QA or real bank-provider verification.

## Next substantive gates
- Contract creation and dual confirmation through actual funding and 12-month
  obligations: integration test against real PostgreSQL and authorized
  fake adapters only inside tests.
- Both terminal paths: cancellation and normal maturity/settlement.
- Replay, external Unknown and reversal protection, financial journal integrity,
  role masking and no duplicated external transfer.
- Final review of business/technical/design page coverage; no assumption that
  seven implemented web branches equal all approved screens.
