# Central and delegated access — planning and existing-contract review

Status: draft planning; no new roles, grants, or production activation authorized. Product direction: central Charkhoone management defines banks, organizations, brokerages and internal staff; each authorized partner manager manages only its own staff and may delegate only approved permissions. The specific role/permission matrix and provisioning contracts are not yet established by this document.

Reviewed main 75946e2fd862594fe4189d769ed183d2a3ff8693 and PR #229 head 9a348a91d3a6b670939556a809d16396b81a8840 (2 commits ahead, 21 behind main, merge base d41b4866e4c2fa8f828bc1835a4b62f8a1cd8b80). Five exact-head workflows passed before this change. Branch integration with current main and the independent admin-session PR #248 must be reviewed before promoting any combined candidate.

## Product owner decision — 2026-12-15: existing panels, delegated access, admin first

Approved product direction (not a release or activation authorization):

- Do not create a new panel for managers or staff. Keep the existing central admin, bank, organization, brokerage and tenant panels. Managers and staff work in the existing panel for their authorized context; functionality varies according to effective permissions.
- Central Charkhoone administration appoints the managers of banks, organizations and brokerages and manages its own internal staff and their permissions.
- Each bank, organization and brokerage manager manages only their own entity's subordinate staff, including assigning, increasing, reducing and revoking permitted access. The central admin panel manages its own subordinate staff in the same manner.
- The tenant panel has no subordinate-staff management or permission-delegation capability. Existing owner/tenant resource relationships remain unchanged.
- Enforce effective authorization in the backend for each protected operation and reflect it in the existing frontend; hiding a menu alone is not authorization. Prevent cross-entity access and delegation beyond the actor's authorized scope. Record changes for audit.
- Complete and obtain acceptance of the entire existing central admin panel before resuming feature development for the other panels. Reconcile approved Business/Technical contracts, Figma, existing routes and backend, integration, permissions, credential lifecycle and browser/security tests; derive a gap backlog before implementing missing capabilities.

This supersedes any proposal to build dedicated staff panels or to advance other panel feature work before central admin completion. The precise permission catalog, delegation mechanics, role/claim mapping, and safe grant-change lifecycle still require contract reconciliation; do not infer new financial or operational authority or silently change existing terminal grant semantics. Existing draft partner-staff work is not automatically accepted or activated. No merge, Stage, QA acceptance, deployment or provider activation is authorized.

Baseline verified on PR #249 head 758a107031e596f859ccab153f34b7ee853c3d80: repository-governance 49546081022, container-images 49546081032, mobile-export-build 49546081058, ci 49546081511, supply-chain-evidence 49546081007 all successful (last workflow passed on retry after HTTP 403). This is CI evidence only, not central admin acceptance.

## Existing contracts and limits

| Surface | Existing evidence | Not established |
| --- | --- | --- |
| Central identities | main docs/implementation/keycloak-user-management-v1.md: platform-admin lists, creates and enables/disables Keycloak accounts; no roles granted by creation | Central partner registration, account-to-domain user binding, manager assignment, credential delivery, granular internal staff permissions |
| Brokerage staff | PR #229 docs/implementation/brokerage-staff-directory.md; own active manager, mapped subject and signed role claim; only pre-cleared identities; viewer/operations; no manager/self mutation | Live issuer role emission, real ingress session, central provisioning/manager revocation contract, authorization of downstream business actions |
| Organization | main docs/implementation/organization-panel-integration-boundary.md: fixture-only, scope every operation to tenant; no general beneficiary roster | Approved partner contract, organization management roles, real sandbox and consent/authority |
| Bank | Existing financial domain is not a permission catalog | Bank entity lifecycle, bank manager/staff permissions, legal scope and real integrations |

The platform-admin realm claim and the draft brokerage manager top-level role claim are distinct existing checks. Do not equate them or accept an unsigned client header. PR #229's synthetic fixture injects the manager role in tests; it does not demonstrate production Keycloak token mapping. Current production Web uses an internal HTTP API origin while the draft brokerage server-side client permits HTTPS (or development loopback HTTP) only. Resolve ingress and authenticated transport explicitly before enabling; do not weaken the HTTPS check or use a demo bearer.

## Work sequence

1. Reconcile existing code/branches and strengthen negative tests for the existing brokerage contract (unmapped subject with role, unlisted mapped identity, inactive partner, audit unchanged on rejected mutations).
2. Specify central partner registry, authoritative identity binding, first manager provisioning/revocation and permissions matrix from approved business contracts. Separate Keycloak account lifecycle, tenant membership and business authorization; no implicit grant on account creation.
3. Implement approved registry and membership contracts with scoped transactions, explicit permissions, audit and repeat-safe operations; separate each partner type unless an approved shared contract exists. Do not invent manager assignment or copy brokerage roles to banks or organizations.
4. Integrate the server-side partner session/ingress and real UI only after corresponding backend contracts, with deny-by-default flags and no fixture promotion. Require cross-tenant, self/escalation, revocation, unauthorized and concurrency tests. Real credential delivery and provider sandbox remain external gates.
5. Code Review, Stage, QA, release approval and monitoring remain distinct. No merge, enabling flags, live migrations, deployments or real financial permissions in this planning/test slice.

Next implementation prerequisite: inspect and reconcile current main with the draft brokerage branch (including migrations, Program registration and actual claim shape), then select the smallest central provisioning contract supported by approved source material. Unspecified policy remains open rather than hardcoded.

## Unified identity extension

The owner-approved mobile/web login direction, owner and tenant resource relationships, and credential lifecycle requirements are recorded in [unified identity and login policy](unified-identity-login-policy-v1.md). Apply those boundaries to the central and delegated access design; do not treat authentication as authorization.


## Owner clarification — operation-level delegation, 2026-12-15

The owner confirmed that locks on existing panel capabilities are dynamic: granting a permitted operation opens it; reducing or revoking it closes it. Read and consequential mutation are independent. Do not equate any staff grant with platform-admin. Existing product/financial rules remain unchanged. Baseline da4287cffe462ef316e651c6561c55c2fb47180a passed all five workflows (49558001857, 49558001950, 49558001977, 49558001873, 49558001852).

### First operation-level draft slice

Two exact read-only capability keys, cases.queue.read and payments.queue.read. No wildcard, implicit grant or inherited mutation. The platform admin's separate GET/PUT /api/v1/admin/internal-staff/nomination/{id}/operation-permissions[/{capability}] maintains a per-capability revision history with expectedRevision (0 before first grant), explicit allowed, idempotent current-result retry, denial of stale conflicting changes and audit in the same transaction. Regrant is explicit at the latest revision, without creating a new staff account. Nomination cancellation invalidates both capabilities; directory grants remain independent. Two separate default-off flags OperationPermissionsEnabled and OperationRuntimeEnabled, plus NominationsEnabled and PilotOperations:Enabled. New authenticated staff GET /api/v1/internal-staff/operations/{cases|payments} reuses the established queue projection under a live nomination/verified subject and operation-specific grant, with the same user-row lock held across the read. No new scope beyond existing central queue data. The old /pilot endpoints retain exact-sub authorization, including reconciliation; a staff read grant never adds an allowlisted pilot subject or opens case detail or mutation. This separate staff authorization candidate is not an approval to enable live processing. No role, financial action, provider mutation, settings change or gateway change. UI/catalog integration, full server route checks, data minimization review, actual issuer/ingress, CI and Code Review remain required. Do not activate prior to those gates.


### Operation grants — admin assignment UI candidate

Baseline ee23a612939bba95e1dba15f2dd6c972f7be3835 passed all five workflows (49561128705, 49561129245, 49561129229, 49561128896, 49561128822). The queue integration tests use isolated PostgreSQL databases; this cleared the observed test failures without changing payment logic. Existing staff-management page adds explicit per-operation grant/revoke forms, default-off CHARKHOONE_ADMIN_OPERATION_PERMISSIONS_ENABLED, strict same-origin and version validation. No fallback on failed read. Staff panel context and navigation expansion, queue page integration, browser testing, ingress authorization and full review remain pending. No financial rules, role, gateway or deployment changes. CI pending.


### Operation grants — existing queue navigation candidate

Baseline 4aa4c5b57e2c5d8b805da1a5dff6106898dad940 passed all five workflows (49564269039, 49564269275, 49564268918, 49564268725, 49564269070). Panel-access adds independent current queue booleans and supports operation-only staff even without a directory grant. Existing dashboard/menu and exact queue pages display authorized capabilities; each queue request reauthorizes in the API, no case-detail or payment mutation links for staff. Server page checks precede queue fetches and the existing case detail page requires admin context. No implicit grant from a menu; no fallback to pilot queues for staff. The existing gateway remains platform-admin-only and default-off flags remain unchanged. Other admin routes, direct RSC navigation, browser tests, data minimization review and PR #248 reconciliation remain prerequisites. No financial rules, role, gateway or deployment changes. CI and review pending.


### Scoped admin route admission candidate

Baseline ad05f7fac5302a8858ea7ed15d3c11d66905f55b passed all five workflows (49565762111, 49565762104, 49565762239, 49565762020, 49565762062). Security review: the client shell cannot prevent an unauthorized server render or direct form POST. Add a default-off Next.js server proxy matching /admin and its descendants. It fetches authoritative panel context with the request bearer from the configured server-only API origin, no redirects or cache, denies unknown/unavailable context, denies all non-read methods and non-exact allowed paths for staff, preserves admin access and exact login GET/HEAD paths. Scoped mode plus preview mode fails closed. Reuse the same parsed context and exact path policy in presentation; no financial data or role changes. Add executable Node policy tests to CI for absent/malformed grants, exact paths, direct mutation denial, independent grants, revocation and existing admin compatibility. This is a candidate defense layer, not verified browser/ingress security. Existing platform-admin-only OAuth2 Proxy/Nginx and independent backend endpoint checks remain mandatory. Real RSC/browser/ingress validation, PR #248 reconciliation, full review and activation remain outstanding. No release or merge. CI pending.


### Delegated user directory read candidate

Baseline ddf56ce15a3d9cc3ad900dac27fcdaf79cfc18d9 passed all five workflows (49567285780, 49567285570, 49567285732, 49567285674, 49567285561). Add exact users.directory.read permission, independent of queues, directory sources and pilot enablement. New default-off UserDirectoryRuntimeEnabled under existing nomination and operation permission flags. Existing identity search projection and validation are reused; the staff API checks mapped verified subject, active nomination and exact grant revision before external read, and rejects the response if that admission changed during provider I/O. No lock is held during external I/O. Admin account creation, enabled-state mutation, credential and delegation endpoints retain their existing policy; no implicit grant. Same existing users page, assignment form, dashboard, menu and exact server route admission reflect read-only access. Tests include negative calls, provider fixture, revocation during request and exact route policy. No real identity integration or expanded service-account permissions. Review data projection and test ingress/browser before activation; gateway and flags remain unchanged. CI and review pending.


### Delegated account creation candidate

Baseline 0dea42632d5e9e987ad5c0e1e81551fa9e914893 passed all five workflows (49568787117, 49568787113, 49568787217, 49568787080, 49568787131). Add users.account.create independent of directory search and account state. Default-off UserCreateRuntimeEnabled, verified mapped subject, live nomination and explicit permission. A provider mutation is admitted under the same user-row lock as permission revocation and records durable attempt audit before I/O. Revocation prevents new admission; an already admitted request may finish, not retroactively undo a provider mutation. Result audit records created/conflict/unknown; missing result remains indeterminate; no automatic retry or rollback claim. Only existing create payload is supported, no role/credential/permission input or real SMS. Existing user page and exact POST form route open only with the create grant, list read remains independent. Account enable/disable remains admin-only: target-account authority and privileged-account protection require explicit contract before delegation. No gateway/flags activation, no real provider use, no merge/deployment. Tests with synthetic provider cover independent rights, invalid payload, audit and revocation during I/O. CI and review pending; browser and ingress validation remain prerequisites.


### Account status mutation safety prerequisite

Baseline 6d00006c9e6b17b609a027c4a8e918cf76f3d6b7 passed all five workflows (49570255643, 49570255646, 49570255761, 49570255655, 49570255629). Existing admin-only account state command now requires explicit boolean, rejects unmapped fields and invalid target, checks exact provider ID and typed current state, avoids redundant writes and sends only enabled to the provider. Existing self-disable prohibition preserved. Server form independently requires admin context and rejects duplicate/unknown fields. Tests use synthetic provider only. Delegating account state is not yet admitted: existing stage realm export declares platform-admin as a client role while the API admin policy reads the realm claim; there is no authoritative all-privileged-target classification or provider-side atomic check protecting target role changes during the mutation. Do not equate missing role evidence with ordinary account, invent an ordinary-account allowlist, or expand the service account's privileges. Resolve issuer role contract and target protection (including account scope, privilege changes concurrent with state mutation, and session revocation) before adding/activating staff account-state authority. No financial rules, role, gateway or deployment changes. CI pending.


### Account protection evidence — read-only candidate

Baseline 9b10a01562a33cfc720dd12ef3b37163bc92a35d passed all five workflows (49571694408, 49571694481, 49571694352, 49571694403, 49571694512). Added admin-only GET /api/v1/admin/users/{id}/protection-evidence, default-off AccountProtectionEvidenceEnabled. Exact target identity, provider effective realm roles and exact charkhoone-api client composite mappings are observed. Known platform-admin in either role namespace or brokerage-staff-manager in the application client returns protected_role_observed; absence returns unclassified, not ordinary. Missing target is 404; provider/malformed/denied evidence is 503. Every successful response explicitly denies delegated mutation authorization. No role fallback, issuer or service-account permission change; no credential, state or role writes. Keycloak 26.7.3 role-mapping API references: https://www.keycloak.org/docs-api/26.7.3/javadocs/org/keycloak/services/resources/admin/RoleMapperResource.html and https://www.keycloak.org/docs-api/26.7.3/javadocs/org/keycloak/services/resources/admin/ClientRoleMappingsResource.html. Tests with synthetic provider cover both role namespaces, manager evidence, empty/customer evidence, denied/malformed/incorrect target and staff denial. This is intentionally incomplete evidence: full target classification, protection against concurrent role changes, issuer reconciliation and session revocation remain unresolved. Do not grant delegated account-state authority from this observation. CI and review pending. No new panel, role, deployment or merge.


### Delegated case detail read candidate

Baseline b144c4dcd6dfb7d15cc830ad3ac97acde3c67bcd passed all five workflows (49572995609, 49572995588, 49572995596, 49572995851, 49572995547). Account-state delegation remains deferred pending authoritative target protection and issuer/session contract. Add exact independent cases.detail.read to the versioned registry, existing operation runtime/pilot flags, admin grant form, panel context, exact GUID read route and existing case detail UI. Read admission uses the same user-row lock as cancellation/revocation. Queue grant alone cannot read detail; detail alone cannot list the queue. Staff read projection uses existing detail fields except raw audit events (explicitly withheld in UI), no reconcile form/action or pilot allowlist expansion. Existing admin detail remains unchanged. Tests cover exact routes, independent permissions, real PostgreSQL fixture, revocation and no mutation. No role, business/financial rule, provider, gateway, release or deployment changes. CI pending. Browser/ingress, projection review and session reconciliation remain prerequisites.


## Owner clarification — 2026-12-17: account provisioning and credential ownership

The central panel creates accounts for internal Charkhoone staff and the appointed managers of banks, organizations and brokerages only. Each partner manager defines and manages its own subordinate staff in the existing scoped panel. Owners and tenants self-register with verified mobile OTP and may privately set an optional password. Account administration and credential ownership are separate: authorized administrators manage account lifecycle and approved access, but never set, see, recover or receive another person's password or OTP. The account holder controls credential setup, change and recovery. No new role grant, automatic promotion, provider privilege change or live OTP activation follows from this clarification. See unified-identity-login-policy-v1.md for the authoritative product direction and unresolved technical acceptance requirements. Existing central management implementation must be reconciled with this scope; do not claim that the current generic account creation form already enforces it.


## Central admin resumption — 2026-12-17

Baseline 257e374008eb98a09dc38bfc4851d52235202945: all six push workflows succeeded. Owner-operated isolated VPS live OTP lifecycle passed; see PR #277 evidence comment. Production activation and device/ingress acceptance remain separate.

The previous generic account creation form/API conflicts with the approved four-category provisioning boundary. Retire the generic admin and delegated create routes (no provider call), suppress legacy create-only effective admission regardless of old flags, preserve historical grant revisions, directory reads and all existing nomination workflows. The existing user screen links to internal-staff and registered partner directories for existing-account nomination; it does not pretend that new scoped accounts can already be provisioned. The next implementation must persist the exact approved category/registered entity and reconcile private staff onboarding, authoritative provider identity binding and appointment separately. No ordinary partner/customer creation via central generic endpoint, no credentials or role assignment, no automatic nomination, no new panel. No release or deployment. CI pending.
