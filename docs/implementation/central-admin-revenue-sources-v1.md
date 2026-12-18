# Platform revenue classification

The admin report reads posted journal lines for the four exact IRR account codes:

- platform-revenue-membership — tenant membership fee determined by the purchased plan.
- platform-revenue-owner-fee — owner service fee (0.5%, shown in the owner settlement preference UI).
- platform-revenue-bank-fee — bank share (2%, shown in bank receive/pay UI as deducted from eligible payments before net bank settlement).
- platform-revenue-brokerage-share — contractual share of brokerage revenue, separate from principal and investment profit. The brokerage resource-profit UI example 35,500,000 / 1,420,000,000 implies 2.5%; it explicitly states the rate depends on the cooperation contract.

These are evidence from UI and business requirements, not proof of an operational payment integration. Do not book sample transactions, assume eligibility from gross principal, hardcode a universal brokerage rate, or infer fees from unrelated ledger accounts. Provider-confirmed fee events, contractual rate snapshots and a balanced idempotent accounting posting flow remain required before automated recognition. The report distinguishes unconfigured revenue accounts from genuine zero balances and excludes unrelated funds. The total is a subtotal of classified ledger records, not evidence that every income stream is integrated.

## Customer receipts

The trusted backend can capture an immutable membership purchase snapshot only from the published catalog revision. Suspended plans cannot start a new purchase; pre-existing snapshots retain the captured price and entitlements. Only a dedicated successful matching IRR membership receipt can post one balanced revenue journal per purchase. A free plan does not produce a revenue journal. Owner fee receipts require the correct lease owner, dedicated successful fee evidence and the exact 0.5% of the verified eligible gross owner receipt, floored to whole rials. No tenant payment, bank principal or UI preview is eligible. The clearing debit is distinct from confirmed cash settlement. The services are not exposed as client endpoints or connected to payment adapters yet; membership activation and refund/reversal require separate verified workflows.

## Verified full revenue reversals

An internal full-reversal service accepts a successful dedicated refund transaction bound to the posted original revenue journal. It validates the original two-line revenue/clearing entry, confirms the exact original whole-rial amount, reverses both original lines, and links the new immutable journal to its original. A database unique guard and provider refund-reference idempotency prevent double reversal. Report totals include the negative entry and the original remains visible. This does not initiate a refund, infer refund eligibility from contract cancellation, revoke membership, or support partial refunds. A genuine provider adapter still must produce the dedicated refund evidence.

## Membership payment-derived activation

The authenticated membership read endpoints publish only current Published catalog plans and the caller's own purchase snapshots. The payment-backed membership state is Active only when the exact original price is posted to the membership revenue account with its matching clearing line. A linked reversal makes it Refunded; an unposted paid plan is AwaitingPayment. Zero-price plans require an explicitly approved free activation flow and are not activated by inference. This is a payment-status/activation read model, not an available-use counter or authorization to allocate financing; usage consumption, financing cap enforcement and refund eligibility still require a separately approved binding workflow. No public payment confirmation or simulated checkout was introduced.

## Explicit membership usage and financing limit

A tenant explicitly selects a paid membership for an already bank-approved/fund-frozen application before lease activation. One use is recorded as immutable history for that application, allocation and contract; the amount is the persisted bank-approved loan, not the theoretical ceiling or client amount. The purchase's captured per-use financing cap and total count are enforced; retries are idempotent and a shared transaction advisory lock serializes usage and membership refunds. A confirmed refund blocks new uses or pending activation but does not erase historical uses or automatically cancel active leases. Return-of-use on cancellation and free-plan activation are not assumed. `MembershipUsage:Enabled` is default-off. When explicitly enabled by an operator after staging/cutover review, the same binding is required before starting a new tenant contribution check and before lease activation; already-started contribution reconciliation continues so actual provider outcomes cannot be lost. Do not enable API/Worker flags inconsistently or on in-flight contracts without reviewed migration. Real checkout/provider confirmations remain external dependencies.
