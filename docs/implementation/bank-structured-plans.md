# Structured bank plans — operator candidate

Authoritative product requirements, approved 2026-12-27:

- The bank manager may define and edit the name, scope (public or exact selected registered organizations), acceptance start/end, financing duration (12 months default, not a locked form value), annual bank rate, minimum/maximum financing amount and aggregate resource ceiling, eligible A1–E3 credit grades, and conditions. Display whole toman, Persian digits, Gregorian dates are internal only. Grade-to-financing ratio remains a central rule; a bank may choose eligible grades, not alter grade-policy history.
- The organization manager maintains the eligible-member roster. Only verified tenants appearing in an active exact organization roster may be admitted to an organizational plan. The organization manager must explicitly accept the exact plan version and select the payer: tenant (0% organization), organization (100%), or an adjustable shared percentage (strictly between). No provider calls, payment posting, or new organization liability from a draft. A signed/consented accepted obligation must snapshot its exact plan version and payer shares; future changes cannot rewrite it.
- Bank plan authoring belongs under Plans, not a duplicate sidebar entry. New plan revisions retain old terms and applications.
- This change stores/edits validated structured drafts; applies migration and narrowly scoped grant SQL. Existing published legacy plans remain unchanged. The structured draft publish route fails closed until the complete operational selection, grade, date, limits, aggregate capacity, rate, schedule length, organization eligibility/acceptance, and payer-share contract/payment checks are implemented and tested. The existing external bank and property verification adapters do not establish that authority. Never publish structured terms through the existing public-only fixed-12-month path.
- Verify with API integration, web SSR, PostgreSQL and end-to-end before operational release. No fake institution, manually fabricated member identity or financial posting.

Structured offers now have a separate, default-off publication gate and exact
immutable catalog version, with organization assignments persisted and protected.
Organization acceptance and beneficiary roster are separate scoped capabilities.
Public 12-month plans have a separate, default-off conditional canonical
selection candidate. The existing public/mobile catalog stays legacy-only.
Case-specific web users must explicitly confirm an exact current published
version within its Tehran acceptance dates and immutable eligible brokerage
relationship. Selection requires the authoritative structured property adapter
marker and its separate registration gate; no existing unavailable or
development adapter supports it. A selected plan is not a credit or payment
approval. After exact trusted contractual evidence, actual verified grade is
checked against plan grades and loan minimum/maximum. Signed manual bank
approval must satisfy the exact grade cap, every contractual monthly interest
amount, and the aggregate committed allocation capacity across all historical
versions of that plan. No capacity release is presumed. Approval and allocation
are not payment execution; the separate destination-aware funding workflow
remains gated. Organizational 12-month underwriting is a separate default-off candidate. It
requires the distinct enabled canonical organization selection and authoritative
structured property registration, exact immutable consent/acceptance/version/
brokerage and payer-share evidence, and the same verified grade/capacity/interest
checks. Existing public catalog selection cannot expose these organizational
offers. No new organization funding or financial authority is inferred. Operational production preflight still refuses the
structured selection and publication gates until actual provider and release
acceptance. The quote policy uses annual rate / 12 for monthly
interest, selected duration for cumulative interest, the grade ceiling and
configured maximum, and exact whole-rial payer splits.
