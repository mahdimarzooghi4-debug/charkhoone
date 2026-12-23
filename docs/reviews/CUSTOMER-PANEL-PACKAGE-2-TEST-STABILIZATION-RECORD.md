# Customer panel — Package 2 test and stabilization record

## Verified exact-head CI baseline

Branch: `feat/web-customer-otp`, Draft/Open PR #283.
Audited SHA: `5dd91bdc3f982a376811cc2984d89a4f0a9ff27c`.
**All five workflows succeeded** at this exact SHA:

| Workflow | Run | Conclusion |
| --- | --- | --- |
| `ci` | `50629886564` | success |
| `supply-chain-evidence` | `50629886618` | success |
| `repository-governance` | `50629886575` | success |
| `mobile-export-build` | `50629886585` | success |
| `container-images` | `50629886622` | success |

The backend Test job reported:
- 86/86 domain tests passed.
- 87/87 infrastructure tests passed.
- 179 API integration tests passed; **4 restore-smoke tests skipped** in the regular integration suite.
- Additional isolated integration invocations in the same backend job passed.
The workflow also passed its web and mobile jobs and release-CI gate.
These are CI results, **not** Stage/Production or external-provider
acceptance, and do not imply that deliberately skipped restore tests passed.

## Source-based behavioral coverage

| Concern | Actual test evidence | Boundary |
| --- | --- | --- |
| Authenticated customer ownership, role-specific contracts, payments and financial history | `MobileBootstrapIntegrationTests.cs`: owner/tenant/other-owner/unknown-subject requests, 404/403 masking, tenant/owner component visibility, scoped and paginated financial history | Test OIDC subject in test factory; not a deployed identity provider |
| Normal maturity, no premature settlement, idempotent transition | `NormalMaturityIntegrationTests.cs` and `NormalMaturityWorkerIntegrationTests.cs` | Synthetic contracts in PostgreSQL |
| Normal settlement unknown → exact confirmation → mismatch → reconciliation and replay | `NormalSettlementServiceIntegrationTests.cs` | Controlled test bank/tenant adapters; no real transfers |
| Definitive failure and missing external bank reference fail closed | `NormalSettlementServiceIntegrationTests.cs` | Controlled test adapter outcomes |
| Open monthly obligation cannot trigger settlement | `NormalSettlementServiceIntegrationTests.cs` | No provider request or settlement evidence |
| Settlement owner/tenant/bank/fund notifications and audit | `NormalSettlementNotificationEvidenceIntegrationTests.cs` | Outbox/audit evidence, not proof of actual delivery |
| Cancellation residual, lost-return, frozen-principal preservation, bank principal return and replay | `CancellationSettlementV2IntegrationTests.cs`, `CancellationBankPrincipalSettlementIntegrationTests.cs` | Simulated provider confirmations |
| Tenant arrears and confirmation mismatch | `TenantArrearsRepaymentIntegrationTests.cs` | Controlled external adapter |
| Source and route integrity on customer web/mobile | Web/mobile jobs and repository release verifiers | Not real-device or live Figma pixel/interaction acceptance |

## Stabilization corrections within package 2

- `71eb626`: introduced the actual PostgreSQL normal settlement
  end-to-end service tests; `c0d32ce` corrected the query against
  a JSONB payload; `ec3163d` fixed a duplicate C# local name.
- `bc2b1df`: added the external-bank-reference requirement test.
- `5dd91bd`: repaired a previously existing notification integration
  test that incorrectly assumed an outbox event type was **globally**
  unique in a shared PostgreSQL test database. It now selects by
  event type **and contractId**, without SQL text matching on JSONB.
- The complete five-workflow gate became green on `5dd91bd`.
  No production service behavior or financial policy was changed
  by these CI corrections.

## Unverified items for the final release-readiness review

1. Four restore-smoke tests were skipped in the normal backend suite;
   this record does not substitute for an actual recovery rehearsal.
2. Live external bank/PSP, SMS, Keycloak, official provider integrations,
   real notifications and production credentials are not validated here.
3. Browser/device QA against a deployed authenticated environment,
   current Figma pixel/RTL/responsive comparison and external success/
   failure drills are not established by this exact-head evidence.
4. Certain Figma-only demo paths remain intentionally unpromoted,
   as catalogued by the Package-1 source-reconciliation record.
5. The backend tests are broad but not an exhaustive security proof:
   operational secrets, external-provider reconciliation and real
   multi-tenant deployment boundaries still need release-specific QA.

## Disposition

Package 2 source-based test work and CI stabilization are **complete for
the repository's available automated gate** at the audited SHA, subject
to the above explicit unverified external/visual/recovery boundaries.
No claim of Stage or Production readiness follows from that conclusion.

This artifact is part of the original three-package limit:
Package 1 audit/reconciliation; Package 2 testing/stabilization;
Package 3 final review and handover. PR #283 must stay Draft/Open and
unmerged, and no deployment occurs without explicit instruction.
