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
Legacy customer selection, eligibility and funding explicitly reject structured
offers until the operational pipeline is ready; this does not enable customer
selection or bank payment. The quote policy uses annual rate / 12 for monthly
interest, selected duration for cumulative interest, the grade ceiling and
configured maximum, and exact whole-rial payer splits.
