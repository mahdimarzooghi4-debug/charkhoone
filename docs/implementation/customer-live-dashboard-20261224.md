# Customer dashboard follow-up (2026-12-24)

Base: `3b3aeca1ae041baa9d959830e25ec902b408ed86`, the session/audience repair candidate derived from the production-compatible API baseline. The operator verified an actual fresh web OTP sign-in and reached `/user/home` after installing the customer-web-only API audience mapper. Do not remove the mapper or repeat creation. The administration/staff authentication and shared reverse proxy are unchanged.

## Dashboard and routes

- Preserve the original Figma-derived RTL dashboard styles and shared sidebar. The live home reads the current customer's bootstrap, financial activity and membership purchases. All counts and amounts come from these responses. Distinguish zero activity from an unavailable response; label bounded recent-history summaries as such.
- Direct server page wrappers choose the existing preview component only when live OTP mode is disabled. Live mode renders the common authenticated customer section component without a host-dependent middleware rewrite. The internal component has no public route; unsupported preview routes are redirected. Repeated or malformed contract IDs reach existing fail-closed validation without silently dropping selection.
- Existing real PDF intake/draft, loan plan list/eligible selection, credit status, membership, account and finance surfaces are linked; no simulated payment, bureau outcome or contract acceptance. Live calculator uses configured public calculation endpoints with explicit toman/rial conversion. Property associations are based on the authenticated user's persisted lease contracts only; no separate property ownership or address claim is inferred. Paginated, consistent, role-scoped reads.
- No database migration or app authentication change. The customer OTP theme font and session fix are inherited from the parent candidate.

## Release gate

Run normal API integration tests with PostgreSQL (including cross-account property test), browser/Next web tests and container/provider packaging at the exact candidate SHA. Verify desktop and mobile layouts against the saved design; then obtain operator approval before any deployment. Real SMS, enrollment and actual customer access on the web and physical mobile remain separate destination smoke checks. Payment, credit bureau and official contract lookup require their actual service credentials/authority. No production deployment by this patch.
