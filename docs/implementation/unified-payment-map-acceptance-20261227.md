# Unified payment map — acceptance workshop 2026-12-27

Baseline audited: deployed `4ad3b91c651fbabf22bbbe27e9cb50c6f87457bf`. This is a requirements map and capability audit, not payment execution approval. No real funds were moved during acceptance. User requested one shared payment service across bank, brokerage, organization and admin; each transaction is recorded once and shown to the exact counterparties. The organization pays its share via gateway; the same verified payment appears to the bank associated with the exact contract. Admin sees all authorized financial activity, including owner payments. Bank/brokerage approvals should eventually cause automatic provider-backed transfers and confirmed accounting documents. Preserve delegated employee capabilities and audit.


## Approved correction — 17:49 Tehran

The user clarified the target payment topology and explicitly selected **bank funding directly to brokerage**, not through CharKhoone. This correction supersedes the destination assumptions in the historical baseline table below. The intended logical routes are:

| From | To | Purpose / accounting boundary |
|---|---|---|
| Tenant | CharKhoone | Tenant contribution (آورده); track separately from recurring payment and platform revenue. |
| Tenant | CharKhoone | Recurring monthly tenant obligation; allocate only against exact contract schedule. |
| Organization | CharKhoone | Organization's share via payment gateway; link to exact obligation/contract and show the confirmed transaction to associated bank and organization. |
| Bank | Brokerage | Direct principal/funding; never route through CharKhoone. Independent confirmation and exact brokerage/fund destination required. |
| CharKhoone | Owner | Contractual owner payout; route to verified exact beneficiary based on schedule and confirmed available funds. |
| CharKhoone | Bank | Contractual bank payment; preserve categories of principal, interest and settlement. |
| CharKhoone | Brokerage | Contractual transfer/contribution to verified brokerage destination; distinguish principal placement from fees. |
| Brokerage | CharKhoone | Contractual return/proceeds; reconcile with actual brokerage confirmation; distinguish realized return from principal and fees. |

Membership fee remains a separate platform revenue flow, not a component of entrusted principal. Cancellation, normal settlement, final principal return and fee directions require separate exact confirmation; do not infer them from the recurring flow. The term "CharKhoone" in this table means the requested logical payment orchestration/receipt route, **not permission to hold client funds in an ordinary corporate account**. Confirm the legally permitted custody and settlement accounts with licensed payment/banking partners, segregate principal and funds from platform revenue, and document exact provider-backed execution and reconciliation before enabling real transfers. On 2026-12-27 at 18:09 Tehran the user chose one fixed brokerage per bank plan. Store the exact brokerage ID on each immutable plan version; capture it on contract acceptance and verify it again before any funding execution. A legacy plan without this binding remains readable but cannot enable real bank-to-brokerage execution. No provider transaction execution or authorization is implied by these product decisions.

## Historical baseline and code audit

| Movement | Existing internal source | Remaining operational boundary |
|---|---|---|
| Tenant membership fee to CharKhoone | [Customer membership](customer-membership-web-v1.md), immutable purchase and revenue [accounting](central-admin-revenue-sources-v1.md) | No customer checkout or real gateway adapter; payment-backed activation must follow confirmed receipt. |
| Bank funding to brokerage/fund | [Bank funding](trusted-bank-funding-reconciliation-v1.md), [bank manual evidence](bank-manual-funding-evidence.md), allocation and immutable freeze | Exact legal destination binding and brokerage attribution, actual bank execution interface and independent fund confirmation. Manual receipt is PendingReconciliation only. |
| Tenant contribution to fund | [Tenant contribution](tenant-contribution-worker-orchestration-v1.md), [lease lifecycle](lease-funding-lifecycle-v1.md) | Real fund confirmation/collection. Principal and tenant contribution remain separately accounted. |
| Organization share and tenant complement | [Organization acceptance](organization-plan-acceptance.md), [organization evidence](organization-payment-evidence.md) | Exact immutable contract acceptance and obligation payer split, gateway checkout and verification, bank/counterparty scoped projection. Current evidence is unallocated and must not be assigned to a lease. |
| Monthly owner and bank payment | [Trusted schedule](trusted-contract-terms-snapshot-v1.md), [obligations](monthly-schedule-provisioning-v1.md), [due lifecycle](monthly-due-lifecycle-v1.md) | Due timestamp and exact beneficiaries/amounts exist internally; current reconciliation queries status, does not initiate a transfer. Determine lawful funding source and confirmed beneficiary account. |
| Actual realized fund return and contractual partner/platform share | [Partner agreements](partner-revenue-agreements-v1.md), [revenue accounts](central-admin-revenue-sources-v1.md) | Real fund statements, contract-linked allocation, exact verified revenue receipt. A fee agreement does not prove fund profit or authorize a transfer. |
| Normal maturity / early termination | [Normal settlement](normal-settlement-v1.md), [owner cancellation](cancellation-owner-settlement-v1.md), [bank principal return](cancellation-bank-principal-settlement-v1.md) | Real provider execution; separate immutable principal, tenant residual and owner residual; no principal use for coverage. |
| Central financial oversight | [Admin payment follow-up](central-admin-payment-follow-up-v1.md), [manual evidence](manual-payment-evidence-v1.md) | Shared projections must derive from exact canonical record/scope. No duplicate data entry, no synthetic success or exposing a third party's receipts. |

## Proposed service and execution boundary

- Keep existing accounting/instruction/external transaction services authoritative; do not build a parallel accounting ledger. A durable, uniquely identified payment intent needs source, verified destination, exact contract and obligation (where applicable), direction, currency and amount, initiating actor/capability, approval snapshot, and immutable idempotency key.
- Preserve distinct "awaiting authorization", "authorized", "queued", "pending/unknown provider result", "confirmed", "failed", "reconciled/posted" semantics. A submitted receipt is separate evidence, not settled cash. One successful provider event posts once, balanced, and is displayed to the permitted source and destination and platform finance. Uncertain return is query/reconciliation work, not an instruction to resend. No duplicate payment from clicking two panels.
- Existing bank funding allocation currently lacks exact brokerage/fund counterparty. User chose a fixed brokerage per plan. Require the exact immutable plan-version binding and contract capture before execution. No join by display name or revenue agreement reference. Current brokerage evidence has explicit grant issuer/counterparty banks but is unallocated; a safe historical projection may show the same PendingReconciliation record to its exact authenticated bank counterparty, not a fictional confirmed transfer.
- Organization gateway and membership gateway must use exact persisted amounts and identities; browser return never proves payment. Verify signed/provider-confirmed reference, amount, payer and target intent with replay and mismatch protection.
- Bank, brokerage, organization employees access only explicit scoped capabilities and live roster; authorization of document intake is not authority to disburse or administer other roles. Admin needs separate authority for execution vs observation.
- No live provider credentials/API spec or confirmed destination bank/fund accounts have been supplied. No real transfer or worker deployment should be activated merely from a green CI result. The currently deployed release explicitly reported `WORKER_ABSENT_NOT_CREATED`; the worker image exists, but live scheduled payment execution is not installed.
