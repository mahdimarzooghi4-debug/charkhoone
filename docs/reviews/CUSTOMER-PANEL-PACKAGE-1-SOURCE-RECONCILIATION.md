# Customer panel — Package 1 source reconciliation and live-route gaps

Baseline audited: branch `feat/web-customer-otp`, parent SHA
`d40ea868917d13e2acd18fa964604564067f3363`.
All five parent-SHA workflows passed. This audit references the actual router,
authenticated frontend modules and repository records
`docs/frontend/figma-coverage.md`,
`docs/frontend/mobile-figma-coverage.md`,
`docs/implementation/mobile-legacy-tenant-financial-quarantine-v1.md`,
`docs/implementation/mobile-owner-shared-legacy-quarantine-v1.md`,
and `docs/implementation/web-customer-otp-release-v1.md`.
It is **not** a fresh live Figma node or pixel-level visual comparison.

## Web: Figma preview versus authenticated customer runtime

| Capability / Figma family | Repository implementation | Authenticated runtime assessment |
| --- | --- | --- |
| Login / OTP | `/login` + customer OIDC gateway | Authenticated isolated OTP flow wired; actual SMS/Keycloak live rehearsal not verified |
| Home | `/user/home` / `LiveCustomerHome` | Live backend bootstrap and activation; bounded counts, not aggregate balances |
| Contracts, dual confirmation | `/user/contracts` → `customer-panel/contracts` | Authorized recent contracts, selectable confirmation, scoped role/terms API |
| Register / Khodnevis | `/user/contracts/register` → `customer-panel/register` | Client-only PDF extraction + user-owned application draft/tracking; no claim of official Khodnevis verification |
| Financing plans | `.../register/plans` → `customer-panel/plans` | Published plans and controlled application selection; no inferred loan approval |
| Membership | `.../plans/membership` → `customer-panel/membership` | Published/persisted purchase evidence and guarded use; purchase checkout is not connected |
| Credit verification | `.../register/credit-verification` → `customer-panel/credit-verification` | Read-only application/partner evidence and guarded flow; external partner readiness separate |
| Receive/pay | `/user/receive-pay` → `customer-panel/receive-pay` | Read-only funding, settlement, monthly progress and paginated financial history; not payment initiation or complete ledger |
| Account | `/user/account` → `customer-panel/account` | Subject-bound account/name/identity data; photo, phone and IBAN preview mutation not promoted |
| Property, calculator, payment/receipt result, owner settlement preference/details and several financing outcome frames | Figma-mapped `/user/**` preview routes | Not promoted to live; current proxy intentionally redirects these away from demo fixtures |

The Figma web coverage record describes **45 top-level visual frames**
with preview routes/states on an earlier implementation baseline. That
is not evidence that 45 authenticated live pages exist or are required
as separate routes. Live runtime currently exposes the seven reviewed
dynamic sections plus authenticated home; remaining designs have to be
evaluated for actual service/provider support rather than copied as fake
money/identity states.

## Mobile: real versus quarantined

- Live authenticated OIDC, persisted home/contract list, shared
  contract confirmation, tenant payment history including role-filtered
  owner evidence, financing/status, membership status and rent estimate
  exist as separate implemented routes.
- Figma preview and named Expo Router paths are not equivalent to
  operational screens. **The shared contract-tracking route is real:**
  it reads authenticated account-bound registration and can create
  a tenant application draft under the existing API guard. **The owner
  `/(owner)/contract-active` route is also real:** it reads persisted
  Owner-role contract terms and masks unrelated contracts. Both are
  correctly reachable from authenticated navigation.
- Other legacy routes, including `/(owner)/receive-pay`, preview
  payment success/receipt screens, settlement preferences, phone/photo
  edits and terminated outcome prototypes, remain quarantined against
  unsupported state or synthetic evidence.
- **CI correction to this audit:** the preceding edit incorrectly
  treated the two restored authenticated routes above as quarantined
  and removed their navigation links. The mobile export gate detected
  this by requiring the owner contract link to remain present. Those
  navigation edits and the contradictory new regression rule were
  reverted to the previously verified implementation.
- **Confirmed web selection issue corrected in this package:** a
  malformed or repeated `confirmation` query previously fell back to
  the contracts list without revealing the bad selection. The live
  page now explicitly refuses it. Query propagation was fixed in
  the preceding package-1 commit; duplicate values reach this guard.
- The web confirmation-selection regression gate remains. The
  previously verified mobile runtime verifier continues to protect
  actual Owner-contract read-model navigation. No new backend
  business rules or external provider interactions are introduced.

## Outstanding and release boundary

1. **Design verification:** independent current-Figma/pixel and
   responsive review remains unverified. Preview coverage should not be
   mistaken for authenticated UI parity.
2. **Intentionally unavailable live flows:** owner settlement
   preference/transfer actions, account change-phone/photo/IBAN,
   payment checkout/receipt, and several preview outcome screens
   require authoritative contracts or external dependencies before
   promotion. Authenticated mobile registration tracking and owner
   contract-detail read models are implemented and must not be
   mislabeled as unavailable.
3. **Package 2:** real service and role-based end-to-end testing,
   financial and replay behavior, browser/device QA with permitted test
   integrations. No external bank/partner successful outcomes fabricated.
4. **Package 3:** final review, evidence, remaining-blocker register,
   release-readiness decision. Explicit owner approval required for any
   merge or Stage/Production deployment.

No standalone new page was created, and no demo-only screen was
promoted to operational state.
