# Admin session and UI reconciliation — draft acceptance contract

## Approved behavior
- Web/admin: sign in once for up to 24 hours, with short-lived access tokens (five minutes) and transparent refresh. A fresh authentication is required after the absolute session limit.
- Mobile: retain the session until explicit logout or a security-related revocation; mobile changes are excluded here.
- Logout: one user action, no confirmation or intermediate provider page; end the current application and identity session, clear the browser cookie and return to the branded login.
- Keycloak is the identity authority; Redis is private session storage, not a new identity authority.

## Scope of this first draft
The admin sidebar submits a native same-origin POST to the gateway's /admin/logout route (no confirmation or prefetch). The gateway rejects GET/cross-origin requests, blocks public direct sign-out and invokes the private proxy sign-out internally. The misleading preview banner is removed only from the actual users list; no other preview page is promoted. Compose/Nginx and release inputs describe Redis-backed sessions, two-minute refresh, PKCE isolation and backend logout. These changes are a candidate, not an exact export of live configuration; the POST guard is a deliberate new hardening change.

## Deployment reconciliation required before merge/release
The operator reported live changes to the Charkhoone-only gateway, Nginx, OAuth2 Proxy, private password-protected Redis, the Keycloak login theme, the admin-web client settings and API runtime permissions. The deployed configuration is not identical to the repository baseline. The live files have not been independently retrieved or diffed. This draft must not be merged or deployed until the tracked gateway contract and secure release inputs are reconciled and tested together. Never commit production credentials, tokens, actual allowed subject IDs, customer data, or session dumps. Do not copy shared Moon gateway configuration wholesale.

Reported operational evidence:
- Branded direct login and the dashboard were observed by the operator.
- The users list returned real Keycloak accounts; the payments and cases lists returned real database results.
- Redis-backed refresh survived the short access-token expiry in a browser test.
- The admin client session idle and max settings were read back as 86400 seconds.
- One-click logout returned to the login form. A direct proxy sign-out reduced reported Redis and Keycloak counts from two to one; subsequent gateway sign-out left one session in each. Counts alone do not prove exact-session removal.
- PKCE S256 remains enabled; per-request CSRF cookie isolation was applied on the server.

Outstanding acceptance: compare exact session identities before/after logout without exposing identifiers; prove current-session invalidation, no unintended cross-session removal, browser history and protected routes after sign-out, no automatic reauthentication after the 24-hour absolute limit, refresh over concurrent requests, and failure handling when the provider is unavailable. Verify the new same-origin POST guard and blocked direct sign-out in the real environment before release (one-click UX does not waive request integrity). Verify the sidebar action against the actual gateway, not against a frontend-only route. Reconcile all deployment assets and pin images with verified immutable digests; preserve no-public-port Redis isolation and least privilege. Review scheduled CI/image drift findings before release.

## Subsequent product scope (not implemented here)
After authentication acceptance, develop the approved central and delegated multi-organization user administration: real partner registration, internal platform staff, partner administrators and their own staff, scoped permission assignment/delegation, revocation and audit. Reuse and review the existing draft brokerage staff work (PR #229), rather than duplicating it. No invented roles or business permissions; no real-payment enablement. Visual adjustments must follow approved Figma and operator feedback. This draft does not change mobile sessions, partner authorization, database grants, or live infrastructure.
