# Package 1 — Customer panel coverage audit and first confirmed fix

## Verified baseline
The starting SHA `bc84602` passed all five workflows. The customer web
implementation has seven dynamic sections: contracts, registration, plans,
membership, credit verification, receive/pay and account. The mobile tenant
home links to contracts, contract tracking, financing status, membership,
payments and profile. These are **implemented-route observations**, not
confirmation that every approved Business/Technical/Figma screen is present.

## Confirmed gap and correction
On mobile, paginated financial history was stored as a page alone and the
render guard checked only page number. Changing `contractId` to another
authorized contract with the same page number could briefly display the
previous contract's history before the fetch effect cleared state. Likewise
a retry could leave a stale history response visible until the effect ran.

Now each successful history response is bound to the exact selected-contract
(or explicit all-contract) scope, page number and retry generation. Rendering
requires that scope to match the current navigation state and account
activation. The existing effect still aborts obsolete requests; the new
render guard protects the interval before effects execute. A CI-enforced
static regression check covers the scope binding.

This is a client presentation correctness/privacy fix; server-side ownership
and contract filtering are unchanged. No new route or financial mutation.

## Scope of remaining package-1 audit
- Compare implemented web/mobile routes with authoritative approved design
  and Business/Technical page requirements; route presence alone is insufficient.
- Audit empty/loading/error/unauthorized states and cross-contract navigation.
- Fix only verified mismatches within the agreed first package.

## Deferred to packages 2 and 3
Package 2: end-to-end financial, authorization and device/browser tests.
Package 3: final independent Code Review, evidence and release-readiness
decision. No Stage/Production deployment or merge without explicit approval.
