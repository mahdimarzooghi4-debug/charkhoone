# Draft bank manual review — candidate, not deployment

Base: 822c577bebe51ac4075e44e57a2156b8e3f7f59b. Separate grant & schema migration (20261226190000). All gates default off.

## Authority and boundaries
- Manual approval evidence is not bank payment, confirmed freeze, ledger entry, funding, contract activation or external bank protocol.
- The existing customer confirmation validates the trusted lease, eligibility grade and exact current consent revision. Only a selected bank with a matching real persisted bank key, active nominated/activated manager and explicit manual-review grant can accept manual-mode submissions.
- ManualReview is an explicit adapter alternative, not a mock provider. In this candidate the existing DI chooses a **single** bank approval adapter: do not switch a deployment with an existing live external provider or pending approvals. Concurrent operation with an external automatic provider requires a separately reviewed bank-specific router, not an invented endpoint or a default fallback.
- The scoped manager must have a current bank-staff role, exact immutable OIDC subject, current internal user mapping, exact verified mobile matching activated bank-manager provisioning; no access via merely a portal cookie or role.
- A manual decision is durable and immutable, bounded by the current eligible loan, tied to the exact application, approval, bank, plan and version, consent hash and bank-issued decision reference. Changed/replayed decision conflicts; no payment evidence is inferred. A revocation/replacement before consumption fails closed for operator review. Pending no decision does not cause a financial transition.
- Only the existing funding service consumes that evidence through IExternalBankApprovalAdapter. Unconfigured external funding/freeze adapter remains indeterminate; no manual evidence fabricates downstream success.
- API exposes consented eligibility grade and maximum, plan title and timestamp; no names, phones, KYC material, payment credentials, or lease plaintext. Internal IDs are used only for routing/forms, not visible labels. No synthetic reference is shown.
- No production flags, compose, client flows, keys, or grants are changed by this patch.

## API (all /api/v1)
- GET/PUT /admin/banks/{partnerId}/manager-nominations/{nominationId}/manual-review-grant
- POST same + /revoke (no body; explicit authenticated platform-admin)
- GET /partners/banks/{partnerId}/manual-review?page=1&pageSize=20
- PUT /partners/banks/{partnerId}/manual-review/{approvalId}/decision with JSON {revision, decision: "Approved"|"Declined", approvedLoanRial: string|null, decisionReference: string}
- PUT success is DecisionRecorded, not Funded. All financial operations remain behind the existing funding service. Queue and decision routes independently gated by server-side scopes.

## Opt-in prerequisites
CentralPartnerDirectory:BanksEnabled, CentralPartnerDirectory:ManagerNominationsEnabled, BankManualReview:GrantAdministrationEnabled (explicit authorization), BankManualReview:Enabled, ExternalAdapters:BankApproval:Mode=ManualReview. Existing bank manager provisioning and exact real bank-plan mapping must be in place; do not mutate placeholder IDs or grant an unverified bank.
Web route /partner/bank/{id}/review independently requires CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED=true plus existing bank-read and ingress gates. BFF POST requires exact HTTPS CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN, trusted forwarded bearer and strict form validation. No credentials in forms. Link from existing shell only after scope is configured. Browser renders Persian numbers, right-to-left labels and decision state without an assumed bank logo.
Admin grant API is supplied; existing admin nomination panel integration is a separate parent task. Never replace existing scoped grants with this one.

## Verification
Integration test added for authenticated scope, consent admission/decision and downstream funding evidence. This draft must pass CI/API/Postgres review before enabling. No payment or production tests.
