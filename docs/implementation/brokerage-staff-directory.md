# Brokerage staff management draft

The public brokerage panel remains a local preview; do not promote its browser profiles to accounts or real permission grants. The authenticated API is disabled until `BrokerageStaff:Enabled=true`.

- `GET /api/v1/brokerages/{brokerageId}/staff`: scoped roster including eligible identities awaiting activation.
- `PUT /api/v1/brokerages/{brokerageId}/staff/{userId}`: `{ "role": "viewer" | "operations", "active": true }` enables or changes a standard role; `{ "active": false }` removes active brokerage access. No finance authority is being granted by this directory.
- Every request requires a valid application JWT, mapped OIDC subject, signed `charkhoone_roles` containing exact `brokerage-staff-manager`, active brokerage and active own manager membership. No cross-broker roster or writes. Manager roles and their own membership cannot be changed through this API.
- Provision the brokerage, confirmed existing OIDC identities, and first manager through individually authorized operators offline. The platform operator pre-clears each eligible identity on the specific brokerage with no role and inactive; the brokerage's manager can then activate, assign, or deactivate its own staff. No invitation, message, password, credential, or implicit user/brokerage creation. Provisioning must follow the same brokerage-row transaction lock so any revoked manager loses access on its next request.
- Audit covers assigning or deactivating with database time supplied by the backend, scoped actor, target and role change. Idempotent exact replay adds no duplicate event. Rehearse schema migration, token issuer/audience/role emission, partner provisions and a real portal session before enabling this route in a customer environment.

## Real staff screen

The protected route is `/partner/brokerage/{brokerageId}/staff`, outside the public preview and not linked from it. The ingress must forward the real OIDC Bearer token on both page reads and same-origin Server Action POSTs; the web forwards it server-to-server only to the explicitly configured API origin, and the API checks the signed role and live membership each time. No client token storage, cookies, credentials, or fallback demo identity are introduced. Set `CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED=true`, the exact allowed browser origin `CHARKHOONE_BROKERAGE_STAFF_WEB_ORIGIN`, and the HTTPS API origin `CHARKHOONE_API_BASE_URL` only after the backend/routing prerequisites above. Missing/denied access does not render a roster or real controls. The desktop/mobile preview remains unrelated to this real route.

Browser smoke used a synthetic bearer and a loopback contract fixture that rejected unauthorized reads and applied fixture role activation/deactivation; separate HTTP integration tests exercised the actual API and PostgreSQL. No live OIDC gateway, real staff or deployed financial service was accessed.

## Draft issuer claim reconciliation

The existing manager capability name is unchanged. The stage realm now declares that exact client role on `charkhoone-api` and uses its existing `charkhoone_roles` access-token mapper. The API accepts only the exact signed claim type/value plus live scoped membership, not generic `brokerage-staff`, the earlier synthetic top-level `role` claim, or a frontend role selection. The stage smoke script is extended to issue and remove the exact role on a disposable account; it must actually run against the pinned Keycloak before issuer evidence is claimed. No existing production role or account is changed. Web partner client mapping, real issuer evidence and activation approval remain open.
