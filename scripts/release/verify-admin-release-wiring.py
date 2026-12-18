#!/usr/bin/env python3
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
COMPOSE = ROOT / "deploy" / "compose.release.yaml"
FINANCIAL_OVERRIDE = ROOT / "deploy" / "compose.central-admin-financial-settings.yaml"
NGINX = ROOT / "deploy" / "nginx" / "charkhoone.conf"
RELEASE_ENV = ROOT / "deploy" / "release.env.example"
WEB_ENV = ROOT / "apps" / "web" / ".env.example"

failures: list[str] = []


def require(condition: bool, message: str) -> None:
    if not condition:
        failures.append(message)


def read(path: Path) -> str:
    if not path.is_file():
        failures.append(f"missing required file: {path.relative_to(ROOT)}")
        return ""
    return path.read_text(encoding="utf-8")


compose = read(COMPOSE)
nginx = read(NGINX)
financial_override = read(FINANCIAL_OVERRIDE)
release_env = read(RELEASE_ENV)
web_env = read(WEB_ENV)

required_compose_tokens = [
    'PilotOperations__Enabled: ${CHARKHOONE_PILOT_OPERATIONS_ENABLED:-false}',
    'PilotOperations__AllowedSubjects__0: ${CHARKHOONE_PILOT_OPERATOR_SUBJECT_0:-}',
    'PilotOperations__AllowedSubjects__1: ${CHARKHOONE_PILOT_OPERATOR_SUBJECT_1:-}',
    'PilotOperations__AllowedSubjects__2: ${CHARKHOONE_PILOT_OPERATOR_SUBJECT_2:-}',
    'PilotOperations__AllowedSubjects__3: ${CHARKHOONE_PILOT_OPERATOR_SUBJECT_3:-}',
    'KeycloakAdmin__BaseUrl: ${CHARKHOONE_KEYCLOAK_ADMIN_BASE_URL:-}',
    'KeycloakAdmin__Realm: ${CHARKHOONE_KEYCLOAK_ADMIN_REALM:-charkhoone}',
    'KeycloakAdmin__ClientId: ${CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_ID:-}',
    'KeycloakAdmin__ClientSecret: ${CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_SECRET:-}',
    'CHARKHOONE_API_BASE_URL: http://api:8080',
    'CHARKHOONE_ADMIN_OIDC_LOGIN_URL: ${CHARKHOONE_ADMIN_OIDC_LOGIN_URL:?set the HTTPS admin OIDC login URL}',
    'image: ${CHARKHOONE_OAUTH2_PROXY_IMAGE:?set an immutable OAuth2 Proxy image reference}',
    '- --client-id=charkhoone-admin-web',
    '- --allowed-role=platform-admin',
    '- --cookie-expire=24h',
    'OAUTH2_PROXY_CLIENT_SECRET: ${CHARKHOONE_ADMIN_WEB_CLIENT_SECRET:?set the admin web OIDC client secret}',
    'OAUTH2_PROXY_COOKIE_SECRET: ${CHARKHOONE_ADMIN_OAUTH_COOKIE_SECRET:?set a unique 32-byte base64url cookie secret}',
]
for token in required_compose_tokens:
    require(token in compose, f"release compose missing admin wiring token: {token}")

require(
    "NEXT_PUBLIC_API_BASE_URL" not in compose,
    "release compose must not expose the admin API origin through NEXT_PUBLIC_API_BASE_URL",
)
require(
    "CHARKHOONE_API_BASE_URL: http://api:8080" in compose,
    "admin web must use the internal API service origin",
)

# A single default-off value must reach both financial execution processes.
for name, source in [("release", compose), ("existing VPS override", financial_override)]:
    for service in ("api", "worker"):
        block = re.search(rf"(?ms)^  {service}:\n(.*?)(?=^  [a-z][a-z-]+:|^[a-z][a-z-]+:|\Z)", source)
        require(block is not None, f"{name}: missing {service} service")
        if block:
            for setting, variable in [
                ("MembershipUsage__Enabled", "CHARKHOONE_MEMBERSHIP_USAGE_ENABLED"),
                ("AdminCatalog__Enabled", "CHARKHOONE_ADMIN_CATALOG_ENABLED"),
            ]:
                require(f"{setting}:" in block[1] and "$" + "{" + variable + ":-false}" in block[1],
                        f"{name}: {service} must receive default-off {variable}")
    require("CHARKHOONE_ADMIN_PARTNER_ORIGIN: " in source, f"{name}: exact admin form origin missing")
require("CHARKHOONE_MEMBERSHIP_USAGE_ENABLED=false" in release_env,
        "membership usage must remain default-off in release environment example")

authorization_forward = "proxy_set_header Authorization $http_authorization;"
require(
    nginx.count(authorization_forward) >= 2,
    "nginx must explicitly forward Authorization to both API and Web upstreams",
)
require(
    "proxy_pass http://api:8080;" in nginx and "proxy_pass http://web:3000;" in nginx,
    "nginx upstream boundaries must remain API=api:8080 and Web=web:3000",
)
require(
    "auth_request /oauth2/auth;" in nginx
    and 'proxy_set_header Authorization "Bearer $admin_access_token";' in nginx,
    "protected admin routes must forward only the OAuth2-Proxy-verified access token",
)
require(
    "location /oauth2/" in nginx and "proxy_pass http://admin-auth:4180;" in nginx,
    "nginx must expose the OAuth2 callback/start routes through the private auth service",
)

required_release_env = [
    "CHARKHOONE_ADMIN_OIDC_LOGIN_URL=",
    "CHARKHOONE_ADMIN_OIDC_ISSUER=",
    "CHARKHOONE_ADMIN_OIDC_REDIRECT_URL=",
    "CHARKHOONE_ADMIN_WEB_CLIENT_SECRET=",
    "CHARKHOONE_ADMIN_OAUTH_COOKIE_SECRET=",
    "CHARKHOONE_OAUTH2_PROXY_IMAGE=",
    "CHARKHOONE_PILOT_OPERATIONS_ENABLED=false",
    "CHARKHOONE_PILOT_OPERATOR_SUBJECT_0=",
    "CHARKHOONE_PILOT_OPERATOR_SUBJECT_1=",
    "CHARKHOONE_PILOT_OPERATOR_SUBJECT_2=",
    "CHARKHOONE_PILOT_OPERATOR_SUBJECT_3=",
    "CHARKHOONE_KEYCLOAK_ADMIN_BASE_URL=",
    "CHARKHOONE_KEYCLOAK_ADMIN_REALM=charkhoone",
    "CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_ID=",
    "CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_SECRET=",
]
for token in required_release_env:
    require(token in release_env, f"release env example missing token: {token}")

require(
    re.search(r"(?m)^\s*NEXT_PUBLIC_[A-Z0-9_]+\s*=", web_env) is None,
    "admin runtime variables must remain server-only in apps/web/.env.example",
)
require(
    "CHARKHOONE_API_BASE_URL=" in web_env,
    "web env example must document CHARKHOONE_API_BASE_URL",
)
require(
    "CHARKHOONE_ADMIN_OIDC_LOGIN_URL=" in web_env,
    "web env example must document CHARKHOONE_ADMIN_OIDC_LOGIN_URL",
)
require(
    "KeycloakAdmin__ClientSecret" not in web_env and "CHARKHOONE_KEYCLOAK_ADMIN_CLIENT_SECRET" not in web_env,
    "Keycloak admin client credentials must remain API-only",
)

for prohibited in (
    "Bearer ey",
    "client_secret=",
    "CHARKHOONE_PILOT_OPERATIONS_ENABLED=true",
):
    require(
        prohibited not in release_env,
        f"release env example must not contain enabled/credential-like production values: {prohibited}",
    )

if failures:
    for failure in failures:
        print(f"admin release wiring verification failed: {failure}", file=sys.stderr)
    raise SystemExit(1)

print("admin release wiring contract verified")
