# Customer financial panel — normal settlement snapshot and access review

The read-only `GET /api/v1/customer/contracts/{id}/normal-settlement-status` endpoint
now reads the role-authorized lease and normal settlement within the **same PostgreSQL
REPEATABLE READ transaction**. This prevents a completed or pending contract status
from being paired with a settlement record read from a different transaction snapshot.
It does not issue banking requests, perform settlement reconciliation, create
financial transactions, or certify an external provider.

The owner sees contract and bank-return *status*, but not bank-principal amount,
tenant-residual amount or tenant-residual status. The tenant sees its own values
as invariant-culture exact decimal strings. The response excludes bank identity,
fund reference, provider transaction ID and beneficiary details.

Integration coverage tests inaccessible and unmapped subjects, no settlement
record, a saved pending/unknown settlement with precise amounts, owner masking,
and the absence of side effects from viewing the status endpoint. The pending
test fixture is removed before the cancellation path in the same test; it is
not treated as proof of a real bank transfer.

A passing CI is not evidence that a real bank or financial partner is integrated.
Full release remains subject to code review, QA, explicit approval and external
provider verification.
