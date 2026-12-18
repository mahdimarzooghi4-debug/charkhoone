# Central admin dashboard runtime v1

The existing Figma 675:43 dashboard reads a protected GET /api/v1/pilot/dashboard. It requires both the existing enabled, exact-sub Pilot Operations policy and platform-admin role. Staff and denied routes are unaffected. No provider request, payment mutation, ledger posting, financial-rule change or deployment is introduced.

- Nonfinal credit applications: exclude ApprovedFunded, Rejected, Withdrawn and Expired.
- Today's external transactions: persisted external transaction creation timestamps in the Tehran calendar day (not the UTC day); counts recorded transactions, not confirmed receipts.
- Open discrepancies: payment instructions with ReconciliationRequired.
- Outstanding partner returns: recorded normal/cancellation bank principal return transactions not yet Succeeded; amount is exact persisted rial text, not an estimate of all partner obligations. Completed settlements: recorded normal/cancellation owner settlement completion timestamps in the Tehran day.
- Near expiry: active contracts with immutable Persian start plus term in the next 30 local dates; unknown if active terms are missing. This is a display window, not a financial or cancellation policy.
- Customers: distinct subjects with committed self-registration bindings in the configured identity realm (not legacy or centrally provisioned staff accounts). OTP sends: today's persisted challenges currently in SendUnconfirmed, not carrier delivery failures or a complete delivery report. Identity source disabled/unavailable gives null without suppressing core results.
- Activity: ten newest persisted audit events, limited to event action, aggregate identity/type and timestamp. No actors, reasons, credentials, personal contact data or provider payload.
- Successful empty numeric reads render Persian zero; unavailable/malformed values render explicit unknown, never fake zero. API response availability is not a claim about external provider health. There is no live calculator/provider health probe in the existing contract.
- Dashboard shortcuts enter their corresponding current screens; partner registration still requires its existing opt-in. Following the operator's 2026-12-18 approval, the manual payment link opens the existing evidence intake; see manual-payment-evidence-v1.md. A manual count is the number of evidence records created today, not payments completed. No operator can mark a provider payment successful or modify balance. Settings and settlement detail panels still require their own operational reconciliation; the dashboard does not present their example values as facts.

No merge or production rollout authorized by this change.
