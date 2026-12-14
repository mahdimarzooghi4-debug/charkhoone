# Admin release wiring V1

This slice closes the repository-side runtime wiring gap between the Admin Pilot Web and the protected Pilot Operations API.

It does not provision or contact a real OIDC tenant, hosting platform, staging environment, bank, fund, or payment provider.

## Runtime topology

The release Compose contract now wires:

- Browser / approved OIDC gateway -> Nginx
- Nginx -> Next.js Web on `web:3000`
- Nginx -> API on `api:8080`
- Next.js server -> protected Pilot API on the internal origin `http://api:8080`
- API -> Charkhoone Keycloak admin API over the dedicated Docker network `charkhoone-identity-admin-api`

The Web API origin is server-only. It is not exposed through a `NEXT_PUBLIC_` variable and is not baked into the image at build time.

## OIDC login and session boundary

The release Compose includes an OAuth2 Proxy service for the `charkhoone-admin-web` confidential OIDC client. It uses the `charkhoone` realm issuer, requires the `platform-admin` realm role, uses PKCE S256, and returns the verified access token through Nginx `auth_request` only to `/admin` and `/api/v1/admin/users` routes. The API independently validates the bearer, audience, issuer, and realm role.

The proxy cookie expires after 24 hours and refreshes the OIDC session hourly. Keycloak realm SSO Session Idle and SSO Session Max should both be set to 24 hours to match the requested operator login window. Keep the access token lifespan short; the proxy refreshes the session without making a stolen access token valid for a full day.

`CHARKHOONE_ADMIN_OIDC_LOGIN_URL` points to the local OAuth2 Proxy start route. The client redirect URI must exactly match `CHARKHOONE_ADMIN_OIDC_REDIRECT_URL` (`https://char-khoone.ir/oauth2/callback`). The API audience mapper must add `charkhoone-api` to the access token only.

The repository does not:

- mint an operator token;
- store an OIDC client secret;
- implement a local password;
- implement a role fallback;
- impersonate an applicant;
- trust an email address in place of `sub`.

Nginx obtains the access token from the authenticated OAuth2 Proxy response and forwards it only to the protected admin surface. User administration additionally requires `platform-admin` in `realm_access.roles`. The API uses a separate confidential Keycloak service account for listing, creating, enabling, and disabling users. Its secret is API-only, and its network does not include the identity PostgreSQL container. See `keycloak-user-management-v1.md` for the setup contract. The UI does not issue passwords or send SMS; account creation still needs an approved credential setup flow.

## Pilot authorization configuration

The API release runtime receives:

- `PilotOperations__Enabled` from `CHARKHOONE_PILOT_OPERATIONS_ENABLED`;
- `PilotOperations__AllowedSubjects__0..3` from the corresponding `CHARKHOONE_PILOT_OPERATOR_SUBJECT_<index>` inputs.

The default is disabled.

If Pilot Operations is enabled with no nonblank allowed subject, API startup already fails closed through `PilotOperationsOptions`.

Authorization remains an ordinal exact match against the authenticated OIDC `sub`.

## Release input contract

`deploy/release.env.example` documents provider-neutral placeholders for release inputs.

No real secrets are committed. PostgreSQL and RabbitMQ credential fields are placeholders only.

The existing release Compose also keeps external partner adapters unavailable and does not enable financial reconciliation by default.

## CI enforcement

The required `container-images` gate now:

1. executes `scripts/release/verify-admin-release-wiring.py`;
2. verifies the expected server-only Web/API and exact-sub Pilot configuration tokens;
3. verifies Nginx explicitly forwards Authorization;
4. rejects reintroduction of `NEXT_PUBLIC_API_BASE_URL` for this admin path;
5. renders `deploy/compose.release.yaml` with fixture values using Docker Compose;
6. records `admin_release_wiring=verified` in SHA-bound container release evidence.

## PostgreSQL evidence

`PilotOperationsIntegrationTests.ReleaseConfiguredPilotOperator_RequiresExactSubject_ForRealPostgresCase` seeds a real PostgreSQL user and credit application.

The test configures the same hierarchical Pilot Operations keys used by the release environment mapping, then proves:

- the exact configured operator subject can read the persisted case;
- a near-match subject is rejected with HTTP 403.

The seeded rows are removed afterward.

## Deliberate external boundary

This slice does not claim that staging or production OIDC is operational.

Real activation still requires:

- the release OAuth2 Proxy image and a secure route from the shared HTTPS gateway to the release Nginx service;
- the `charkhoone-admin-web` client secret and unique cookie secret in the server-only environment file;
- the `charkhoone-admin-api` service account secret in the API-only environment;
- an access token containing both the `charkhoone-api` audience and the `platform-admin` role;
- real operator `sub` values;
- the Keycloak service account with only the documented user-management roles;
- the identity stack started first so it creates the dedicated API network;
- an approved credential setup/delivery flow before created accounts are used;
- real deployment/server credentials;
- normal staging promotion evidence for the exact release SHA.
