# Package 2 — Normal settlement PostgreSQL resilience suite

## Base and scope
Package 1 was admitted with all five exact-head workflows green at
`988df24741f09b297195399b5b22f4bfbfedab88`. This is the **first
test slice inside package 2**, not a fourth package or a production run.

A new PostgreSQL integration test exercises the actual
`EfNormalSettlementService` with uniquely seeded 12-month closed
contracts, confirmed fund-freeze identity, persisted frozen principal,
tenant-contribution ledger accounts and journal evidence. Test-only
bank/tenant adapters return controlled outcomes; no bank, SMS, fund,
payment provider or live credentials are contacted.

## Assertions
1. An indeterminate bank result leaves the contract SettlementPending,
   records an Unknown external result, creates no settlement journal and
   never calls the tenant adapter.
2. On retry, exact bank confirmation creates the bank-return journal,
   while a tenant provider's wrong confirmed amount remains Unknown
   without posting the tenant-return journal or settling the contract.
3. Exact tenant confirmation subsequently settles the contract once,
   with two balanced settlement journals, two succeeded external
   transactions, original frozen principal unchanged, one transition,
   one financial-completion audit and one outbox event. A further replay
   returns AlreadyCompleted without calling adapters again.
4. A definitive bank failure stays terminal on replay and posts no
   settlement journal.
5. An open monthly obligation blocks the settlement *before* any
   settlement or external transfer evidence is created.

## Remaining package 2 verification
This test slice does not yet verify live bank integrations, browser
and Android user journeys, cancellation end-to-end or all security
and authorization edge cases. They remain part of the same bounded
package 2. Run exact-head CI before claiming tests pass.
