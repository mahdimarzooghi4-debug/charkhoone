# Central admin payment follow-up

Owner approved completing payment detail, settlement and reconciliation queues without redesign of the approved case/payment lists. Payment and case pagination now use an extra row from the same ordered query, not a guessed total count. Payment detail reads the exact payment instruction ID and the existing queue projection, including exact decimal text; it does not infer a ledger or provider confirmation.

The settlement list is protected by both the pilot exact-subject policy and central platform-admin policy. It shows the two separate normal maturity transfer legs and the cancellation owner residual plus the separate persisted cancellation bank-principal return evidence, where recorded. It does not infer a bank return from owner settlement completion. No new settlement type, liability, amount or transfer is computed.

The central reconciliation view shows the real PaymentInstruction states ReconciliationRequired, Unknown and Pending, and the separately authorized manual evidence queue. Amounts are payment instruction amounts or receipt amounts, not computed discrepancies. Existing receipt retrieval remains attachment-only. The view and settlement list are read-only; no manual state override, provider approval, financial posting, or fake result. Manual approval requires a separate reviewed provider/evidence contract as documented in manual-payment-evidence-v1.md.

No production flags, migrations, ledger logic, provider adapters or deployment changes.
