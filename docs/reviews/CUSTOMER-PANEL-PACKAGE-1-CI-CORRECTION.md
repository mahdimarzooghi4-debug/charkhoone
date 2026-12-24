# Package 1 — Correction after exact-head mobile CI failure

Parent `94208f5f094ab8648bd9cf7e1310b61863d4355a`:
`mobile-export-build` failed at `Verify mobile runtime API/OIDC wiring`
with `only persisted owner contracts may link to owner contract details`.
The original test explicitly expects an Owner-role contract card to
link to `/(owner)/contract-active` with its exact persisted contract ID.

Root cause: the preceding source audit incorrectly relied on an older
quarantine document and failed to inspect the CURRENT implementation of
`apps/mobile/app/(owner)/contract-active.tsx` and
`apps/mobile/app/(shared)/contract-tracking.tsx`. Both were later
replaced with authenticated, persisted read/application paths; neither
is the quarantined placeholder described in the older decision note.

Fix: restore the verified `d40ea86` versions of the tenant home,
shared contracts and mobile runtime verifier. Retain the unrelated
web confirmation-ID fail-closed fix from `94208f5` and its guard.
Update the cross-route audit to reflect current source reality.
No additional feature scope or fourth work package introduced.

Do not declare this correction CI-green until exact-SHA workflow
results have completed.
