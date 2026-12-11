# Brokerage staff management draft

The public brokerage panel remains a local preview; do not promote its browser profiles to accounts or real permission grants. The authenticated API is disabled until `BrokerageStaff:Enabled=true`.

- `GET /api/v1/brokerages/{brokerageId}/staff`: scoped roster including eligible identities awaiting activation.
- `PUT /api/v1/brokerages/{brokerageId}/staff/{userId}`: `{ "role": "viewer" | "operations", "active": true }` enables or changes a standard role; `{ "active": false }` removes active brokerage access. No finance authority is being granted by this directory.
- Every request requires a valid application JWT, mapped OIDC subject, signed `role=brokerage-staff-manager`, active brokerage and active own manager membership. No cross-broker roster or writes. Manager roles and their own membership cannot be changed through this API.
- Provision the brokerage, confirmed existing OIDC identities, and first manager through individually authorized operators offline. The platform operator pre-clears each eligible identity on the specific brokerage with no role and inactive; the brokerage's manager can then activate, assign, or deactivate its own staff. No invitation, message, password, credential, or implicit user/brokerage creation. Provisioning must follow the same brokerage-row transaction lock so any revoked manager loses access on its next request.
- Audit covers assigning or deactivating with database time supplied by the backend, scoped actor, target and role change. Idempotent exact replay adds no duplicate event. Rehearse schema migration, token issuer/audience/role emission, partner provisions and a real portal session before enabling this route in a customer environment.
