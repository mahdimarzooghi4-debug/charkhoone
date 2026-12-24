# Customer financial panel — consistency and lifecycle delivery

The customer's contract-specific financial history is **read-only**. Every request derives the
tenant/owner role from the authenticated identity and the persisted lease contract. Missing or
unauthorized contract identifiers both return 404. A valid owned contract with no payment
instructions returns an empty page, not another contract's history.

The history query now uses a PostgreSQL REPEATABLE READ transaction around contract access,
paginated payment instructions and external Unknown evidence. The UI treats both an instruction
marked Unknown/ReconciliationRequired and a matching external Unknown transaction as requiring
reconciliation. Neither the status endpoint nor reading the panel initiates a payment, settlement
or bank call. No beneficiary, provider, external reference or ledger account is returned.

In the mobile customer payment screen, account activation is independent from paging; changing
the history page does not re-fetch the selected contract's funding, maturity, cancellation or
monthly evidence. Switching contracts, signing in again or explicitly retrying refreshes evidence.
Every request uses cancellation and an active-generation guard to reject stale responses.

## Verified CI gates required before closing this package

- Backend Postgres integration tests for owner/tenant, inaccessible scope, owned empty scope,
  pagination, reconciliation and exact string money.
- Web customer-panel checks and mobile type/export build.
- Repository governance, supply-chain evidence and container workflows.

CI passing is not Production acceptance. Final real-provider and financial evidence tests,
independent Code Review and QA must still be completed before Release Approval. No Stage or
Production deployment is authorized by this package.
