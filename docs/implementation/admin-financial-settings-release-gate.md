# Financial admin acceptance gate — PR 281

Do not mark ready for release on CI alone. This is a staged acceptance checklist, not evidence that checks already passed.

- [ ] All five workflow runs green on exact final head; review tests and diff for security, finance and migration integrity.
- [ ] Rehearse database migration on separate staging copy; backup and verify rollback restrictions. Apply `deploy/admin-financial-settings-grants.sql` as DB owner only, after migration; verify effective least-privilege rights and run as real API role. No broad grants or live changes during rehearsal.
- [ ] Test admin sign-in and negative staff/admin authorization. Verify persisted calculator limits, ratio, concurrency, boundary inputs and actual public web/mobile behavior (configured estimate applies to admin/web/mobile; binding contract terms stay unchanged).
- [ ] Test membership new/edit draft/publish/suspend/reactivate/delete unused draft, and confirm payment-derived activation and refund status of real purchase snapshots, then verify actual checkout and entitlement consumption before enabling a binding flow.
- [ ] Test separate signed bank and brokerage contracts: multiple different rates for same partner, duplicate references, invalid rate/date, correct directory, audit, independent records; verify no overwrite or deletion.
- [ ] Test four classified income sources, exclusions for principal and pass-through funds, reversals, source-level missing account indicators, periods, receivables, exports, and exact totals. Confirm real provider-confirmed payment and settlement events drive balanced/idempotent posting with applicable contract ID and plan snapshot; no fabricated records.
- [ ] Test all admin routes and actions at desktop and mobile widths, actual Persian text/dates and currency units. Verify no mock values appear as live evidence and no unrelated UI redesign.
- [ ] Perform end-to-end staging acceptance with real representative data and independently reconcile totals; obtain explicit approval before merge/deploy. External provider integrations cannot be claimed operational without provider evidence.

## UI finishing package

The operator confirmed the new central-admin navigation item is the income report, labelled «درآمدها». The existing Figma palette, typography, shell and permission checks remain. Responsive changes keep the permitted links visible at phone widths, consolidate settings detail navigation into the existing six-tab component (SMS remains under integrations), and provide direct links from the income report to the bank/brokerage directories and source-ledger filters. Financial posting, authentication and permissions are unchanged by this package. The code review and CI do not establish pixel-level or live browser acceptance; verify the actual authenticated admin at 390, 768 and 1440 px, keyboard focus, scrolling, Persian labels and logout in staging before deployment.

## Pre-release review, 2026-12-18

Reviewed exact PR head `feea11739aae4bffb6739d6069bfd9bff5604612`: five workflows green (CI #2243, container #1003, mobile export #1448, governance #982, supply chain #987). Backend: 86 domain, 86 infrastructure and 171 API integration tests passed; the four restore-only tests skipped in the normal run then passed in the separate PostgreSQL restore drill. Web: 33 passed; mobile: 6 passed. The restore drill and role/DDL audits ran on disposable CI PostgreSQL, not the live server.

Review found that the membership usage switch was not wired to both release processes, and the standalone release compose did not propagate the exact admin POST origin. This corrective package wires a shared default-off switch into API and Worker, rejects usage without catalog configuration, adds a reviewed VPS overlay without replacing the existing server compose, and adds disposable role grant checks for the three immutable financial history tables. Settings/catalog form routes now explicitly check platform admin access in addition to the upstream API guard. CI must be rerun on this corrective commit before promotion.

For staging only: review the existing compose and reference the overlay `deploy/compose.central-admin-financial-settings.yaml` after migration/grant verification; configure the exact HTTPS admin origin. Keep membership consumption enforcement false until real provider checkout/receipt readiness and in-flight contract acceptance are demonstrated. Do not copy production data or secrets to CI. Do not claim successful authenticated visual QA, real payment integration, period filters/exports or live runtime grants from the above CI evidence. Production deployment and merge remain approval-gated.
