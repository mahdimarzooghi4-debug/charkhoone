# Customer panel — Package 3 final review and handover (Draft PR #283)

## Review identity and frozen evidence

- Repository: `mahdimarzooghi4-debug/charkhoone`
- Branch: `feat/web-customer-otp`
- PR: `#283`, Draft/Open, **not merged** into `main`
- Reviewed exact source SHA: `2411ad90722623fc742eaa0ecbf7bf439af67721`
- PR base: `main`, inspected base SHA `50688255efe7e0c31deb0044ce52c2a5675c231d`
- Review surface: **94 changed files**, **76 commits**, with ~5,464 additions and 243 deletions as reported by PR metadata. Review submissions, inline threads and PR discussion: **none found** at review time. This document is a source review and handover record, not an independent approved PR review.

All five exact-source SHA workflow results:
| Workflow | Run | Conclusion |
| --- | --- | --- |
| `ci` | `50632069834` | success |
| `supply-chain-evidence` | `50632069752` | success |
| `repository-governance` | `50632069855` | success |
| `container-images` | `50632069802` | success |
| `mobile-export-build` | `50632069777` | success |

The preceding package-2 PostgreSQL test record reports 86 domain,
87 infrastructure and 179 API integration tests passed; four
restore-smoke tests skipped in the regular integration run. See
`docs/reviews/CUSTOMER-PANEL-PACKAGE-2-TEST-STABILIZATION-RECORD.md`.
CI green does **not** close operational, design or provider gates.

## Reviewed implementation boundaries

1. **Web ingress and routing.** `apps/web/src/proxy.ts` blocks direct
   `/customer-panel/**` requests, exposes only the intended `/user/**`
   rewrites when the OTP flag is on, removes demo-only navigation,
   preserves all occurrences of `contractId` and `confirmation` for
   downstream validation, and keeps no-store headers on internal
   customer views. Target page and parsers reject invalid selections.
   The protection assumes the deployed gateway/Nginx topology is the
   reviewed one; it is **not** proof that ingress can never be bypassed.
2. **Server-to-API auth.** `apps/web/src/lib/customerPanelApi.ts` reads
   `x-forwarded-access-token` server-side and calls allowlisted API
   paths with a no-store, bounded-time HTTP request. This header must
   only be trusted behind the actual authenticated customer proxy.
   `deploy/nginx/customer-routes.conf` explicitly clears incoming
   forwarded-token/authorization headers; `deploy/compose.customer-otp.yaml`
   configures a dedicated OIDC gateway, PKCE S256 and separate cookie.
   **Operational verification still required:** enforce public ingress
   and direct-upstream isolation, trusted-proxy ranges, TLS, token
   audience, logout/refresh and exact client/redirect settings.
3. **Role-bound financial reads.** `CustomerFinancialActivityEndpoints.cs`
   requires an authenticated subject, maps it to the internal user,
   checks the selected contract against TenantUserId or OwnerUserId,
   and selects BankInterest for tenants and OwnerPayment for owners.
   Paginated rows and external Unknown evidence are read within one
   repeatable-read snapshot. Normal settlement projection stays
   read-only; it does not initiate a transfer.
4. **Mobile role/selection.** `apps/mobile/app/(tenant)/payments.tsx`
   explicitly rejects invalid contract selection; its paginated
   activity state is scope-keyed to contract/page/retry. Owner
   contract detail and tenant contract registration are authenticated,
   persisted routes, not mock/quarantined placeholders. Other old
   financial success/receipt or account mutation previews remain
   excluded as described in Package 1.
5. **Financial replay/fail-closed.** PostgreSQL service tests
   cover Unknown, invalid bank external reference, amount mismatch,
   confirmed reconciliation, terminal failure, open obligations,
   exact journal/outbox persistence and replay. Controlled test
   adapters do **not** establish live provider behavior.
6. **Activation boundary.** The OTP overlay is opt-in. The deployment
   documentation requires dedicated secrets/clients, a real SMS
   provider, private TLS, rate limits and preservation of the
   existing admin/Moon environment. This review did not activate
   the overlay or deploy it.

## Outstanding blocking gates — do not silently waive

| Area | Evidence not established | Required before operational activation/release |
| --- | --- | --- |
| Real identity/SMS | Real Keycloak client/browser journey, SMS.ir test delivery, replay/expiry/abuse limits and audience isolation | Execute approved non-production rehearsal against the actual configured identity/proxy |
| Ingress/security | Direct web/API reachability constraints, spoofed header rejection, trusted proxy/CIDR/TLS and cookie/session expiry | Infra review and authenticated/unauthenticated browser penetration-oriented checks |
| Banking/providers | Live sandbox/provider reconciliation, reference binding, failed/indeterminate outcomes, bank/tenant transfer verification | Owner-approved integration tests with real authorized provider endpoints; never synthetic success presented as real |
| Design/UX | Current Figma-to-runtime pixel/RTL/responsive acceptance, browser and Android device journeys | QA on actual built/deployed UI against approved frames and supported devices |
| Recovery | Four skipped restore-smoke tests; no independently verified backup/restore operational drill here | Apply recovery rehearsal to an isolated, authorized test environment and preserve evidence |
| Coverage/completeness | Preview-only property, payment checkout/receipt, owner settlement preference and account phone/photo/IBAN mutations remain unavailable | New explicit Business/Technical approvals and provider contracts, or keep these paths disabled and document as unsupported |
| Peer review/change management | No GitHub review submissions found; PR remains Draft | Independent review/approval and explicit user instruction for review readiness/merge |

These are explicit **release blockers or scoped functional exclusions**,
not reasons to manufacture local mock confirmations or activate
unapproved features. CI checks source/build/integration behavior,
not deployment-specific security, external systems, real devices,
restores or pixel-perfect visual acceptance.

## Final disposition

- **Package 1:** source/route audit and corrections documented.
- **Package 2:** automated test stabilization closed at green exact SHA;
  remaining non-automated QA limitations preserved.
- **Package 3:** this source review and final handover record assembled.
  **Repository engineering handover: documented.**
  **Independent approval: NOT RECORDED.**
  **Stage/Production admission: BLOCKED pending the gates above.**
  **PR #283: must remain Draft/Open/unmerged.**
  **External provider calls and real-money transactions: NONE performed.**
  **No fourth package is authorized.**

This review's observations are scoped to inspected source files,
the repository's CI evidence and recorded tests. It is not a
claim that every one of the 94 changed files underwent a line-by-line
independent security audit. Future operational release work requires
separate authorization; no merge/deployment approval is implied.
