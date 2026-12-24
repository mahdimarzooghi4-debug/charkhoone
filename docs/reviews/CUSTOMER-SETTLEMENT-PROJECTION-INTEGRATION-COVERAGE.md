# Customer financial panel — PostgreSQL role projection test coverage

This package extends the existing real-PostgreSQL customer integration fixture,
which already exercises role isolation, exact rial strings, contract-scoped
financial history, unknown external reconciliation, funding evidence and
cancellation/reversal masking.

## Newly exercised normal settlement read states
- No settlement record: `NotStarted` and no read-side mutation.
- Pending contract with `Unknown` bank transfer and `Pending` tenant residual:
  exact tenant amounts, owner masking, no private references.
- Completed settlement projection with `Settled` contract and `Confirmed`
  transfer statuses: both parties see completion time; only the tenant sees
  its own principal/residual amounts. The fixture is reset before subsequent
  cancellation tests.
- Inaccessible subject returns NotFound and unmapped identity returns Forbidden.

The completed row is explicitly test-seeded. **It does not simulate or certify
a bank transfer**, prove journal postings, or replace a full end-to-end
maturity and settlement engine test. The next integration work must exercise
actual service transitions, retries and ledger evidence using authorized test
adapters and PostgreSQL, without calling real financial providers.

Release gates remain independent code review, actual browser/device QA,
Business/Technical and Figma reconciliation, external provider verification,
explicit approval and deployment admission.
