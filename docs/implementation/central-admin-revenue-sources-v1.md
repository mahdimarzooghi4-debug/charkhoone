# Platform revenue classification

The admin report reads posted journal lines for the four exact IRR account codes:

- platform-revenue-membership — tenant membership fee determined by the purchased plan.
- platform-revenue-owner-fee — owner service fee (0.5%, shown in the owner settlement preference UI).
- platform-revenue-bank-fee — bank share (2%, shown in bank receive/pay UI as deducted from eligible payments before net bank settlement).
- platform-revenue-brokerage-share — contractual share of brokerage revenue, separate from principal and investment profit. The brokerage resource-profit UI example 35,500,000 / 1,420,000,000 implies 2.5%; it explicitly states the rate depends on the cooperation contract.

These are evidence from UI and business requirements, not proof of an operational payment integration. Do not book sample transactions, assume eligibility from gross principal, hardcode a universal brokerage rate, or infer fees from unrelated ledger accounts. Provider-confirmed fee events, contractual rate snapshots and a balanced idempotent accounting posting flow remain required before automated recognition. The report distinguishes unconfigured revenue accounts from genuine zero balances and excludes unrelated funds. The total is a subtotal of classified ledger records, not evidence that every income stream is integrated.
