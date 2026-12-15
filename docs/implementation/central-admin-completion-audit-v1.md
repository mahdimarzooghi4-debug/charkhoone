# Central admin completion — initial repository audit

2026-12-15. Owner clarification: the only product change is user/staff management and delegated access, as recorded in central-delegated-access-planning.md. All other existing design, business and technical contracts remain in force. Complete the existing central admin before further feature development on other panels. No new panel, financial rule, or provider contract is authorized.

Baseline PR #249 head 1dcaaace43c29fd1647377c612afa9740fe516b9: all five workflows passed (49549338177, 49549337876, 49549337692, 49549337797, 49549337735). Draft only.

Design reference supplied by owner: https://www.figma.com/design/kIJQxlRhLRhjCCckMfcmsa/charkhooneh-platform?node-id=675-42 . Direct Figma inspection blocked by Starter MCP call limit; node IDs below are existing code annotations, not fresh visual verification. This is a first-pass repository audit, not a complete screen/operation inventory, approval or production readiness.

## Evidence and gaps

| Existing surface | Evidence at baseline | Remaining work |
| --- | --- | --- |
| Dashboard | apps/web/src/app/admin/page.tsx (675:43); links to cases, payments and settings; no live aggregate data in this page | Reconcile existing approved dashboard contract; do not invent metrics |
| Users and partner directory | docs/implementation/keycloak-user-management-v1.md, admin-partner-directory-web-v1.md, internal-staff-identity-registry-v1.md, central-bank-organization-directory-v1.md, central-brokerage-registry-v1.md | Complete approved effective permissions in existing panels; real manager activation, safe permission changes, credential lifecycle and browser tests remain |
| Cases | docs/implementation/admin-pilot-web-v1.md; apps/web/src/app/admin/cases/page.tsx; protected persisted pilot case queue/detail and named reconcile per contract | Verify existing detail and all action boundaries; reconcile exact-sub pilot authorization with approved staff model before extending access |
| Payments queue | apps/web/src/app/admin/payments/page.tsx; documented protected persisted read-only pilot payments | Audit detail and approved actions; no manual override |
| Manual payment | apps/web/src/app/admin/payments/manual/page.tsx (730:12), disabled illustrative form | Do not enable until an existing approved payment evidence/authorization contract is located; never treat operator entry as provider success |
| Reconciliation | apps/web/src/app/admin/payments/reconciliation/page.tsx, static preview rows | Reconcile actual persisted reconciliation workflow and read contract |
| Settlements | apps/web/src/app/admin/payments/settlements/page.tsx, static preview rows | Read authoritative settlement evidence; preserve existing settlement rules |
| General settings | apps/web/src/app/admin/settings/page.tsx (721:12), static metrics/services and disabled controls | Real status and approved setting contract, no synthetic production/health status |
| Calculator | apps/web/src/app/admin/settings/calculator/page.tsx (732:12), static rule/version list | Map existing calculation contracts and approved configurability; never make fixed financial rules editable merely because a preview contains a control |
| Website | apps/web/src/app/admin/settings/website/page.tsx (732:89), static content status and disabled inputs | Approved content and publishing contracts |
| SMS | apps/web/src/app/admin/settings/sms/page.tsx (732:166), static provider/template/status | Real approved provider, credential and template contracts; no simulated delivery |
| API integrations | apps/web/src/app/admin/settings/integrations/page.tsx (732:243), static service/credential/status | Real evidence and approved safe configuration; never expose secrets or fake health |
| Financial products | apps/web/src/app/admin/settings/financial-products/page.tsx (755:12), static product list | Reconcile approved existing versioned plan contracts; no fabricated prices, fees or ceilings |
| Membership plans | apps/web/src/app/admin/settings/membership-plans/page.tsx (945:12), static plan list | Locate approved plan contract, preserve actual domain rules; no fixture values promoted |

The settings pages' hardcoded examples and disabled controls do not establish approved values, runtime behavior, or a backend gap by themselves. Check each corresponding backend domain and existing documents before implementing. The pilot API's exact-sub allowlist and platform-admin ingress must not be bypassed to implement staff access. Internal staff currently have only three explicit read-only directory permissions; the existing terminal grant lifecycle requires reconciliation with the approved increase/decrease direction. Do not copy all platform-admin rights to staff.

## Next slices

1. Complete operation-level inventory for existing central admin, including descendants, APIs, guards and test evidence. Locate existing approved contracts and distinguish missing frontend integration from missing backend. Keep unresolved business decisions explicit.
2. Finish central user management and effective permissions in existing surfaces, with least privilege, scope, revocation, audit and negative tests; do not enable new partner panel functionality now.
3. Complete existing case/payment and settings capabilities against approved contracts, using real evidence and no mock fallback. Prioritize safe read contracts before consequential mutations.
4. Credential lifecycle and browser/security checks; actual provider-dependent work remains blocked until prerequisites are supplied. Figma reconciliation and acceptance remain separate gates.

No merge, Stage, deployment, actual financial operation, design change, or production activation authorized.
