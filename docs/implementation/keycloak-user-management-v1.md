# Keycloak user management V1

This slice connects the Charkhoone admin users page to the independent Charkhoone Keycloak realm. It lists real identity accounts, creates enabled accounts, and enables or disables an account. It does not import demo users or modify the Moon identity service.

## Authorization

- The caller must have a valid API bearer token from the approved OIDC gateway.
- The API additionally requires the exact `platform-admin` realm role in the token's `realm_access.roles` claim.
- The browser user's `platform-admin` role is separate from Keycloak console administration.
- The API service account is backend-only and must never be given to a browser user.

## Keycloak service account

In realm `charkhoone`, create a confidential client named `charkhoone-admin-api` with service accounts enabled. Disable standard flow and direct access grants. Give its service account only the `realm-management` roles `query-users`, `view-users`, and `manage-users`. Keep the generated client secret outside Git and set it only in the API runtime environment:

- `CHARKHOONE_KEYCLOAK_ADMIN_BASE_URL=http://charkhoone-identity-admin:8080/`
- `CHARKHOONE_KEYCLOAK_ADMIN_REALM=charkhoone`
- `CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_ID=charkhoone-admin-api`
- `CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_SECRET`

The API reaches this alias through the internal Docker network `charkhoone-identity-admin-api`. Only the API and Keycloak join this network; PostgreSQL remains on its separate identity backplane. The API obtains an access token with the client-credentials grant. If these settings are absent or Keycloak is unavailable, the admin-user endpoints fail closed with HTTP 503. They do not use a master-realm credential or the public Caddy admin paths.

## Account creation

New accounts are enabled with `UPDATE_PASSWORD` as a required action, are not marked email-verified, and receive no administrative role. This slice does not send SMS or email, so a newly created account must not be used until a credential setup/delivery flow is configured.

## Endpoints

- `GET /api/v1/admin/users?search=&page=1&pageSize=25`
- `POST /api/v1/admin/users`
- `PATCH /api/v1/admin/users/{id}/enabled`

The API returns only user identity metadata and never returns credentials or tokens. Disabling the currently authenticated operator is rejected to reduce accidental lockout.

## Remaining production prerequisites

- Configure the approved OIDC gateway so the web runtime receives the user's bearer token.
- Configure a production API audience/client and include realm roles in its access token.
- Create the backend service-account client and set its secret in the API runtime.
- Connect a real credential delivery flow (SMS remains provider-dependent).
- Review the deployment and verify the live route before enabling real account operations.
