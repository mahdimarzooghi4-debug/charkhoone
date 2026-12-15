#!/usr/bin/env python3
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
COMPOSE = ROOT / "deploy" / "compose.release.yaml"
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

sidebar = read(ROOT / "apps/web/src/components/admin/AdminSidebar.tsx")
shell = read(ROOT / "apps/web/src/components/admin/AdminShell.tsx")
require(
    '<form method="post" action="/admin/logout"' in sidebar
    and '<button type="submit" className="admin-sidebar__link admin-sidebar__logout">' in sidebar
    and "خروج از حساب کاربری" in sidebar,
    "admin logout must be a native POST navigation to the gateway logout route",
)
require(
    re.search(r'<Link[^>]*href="/admin/(?:logout|login)"[^>]*admin-sidebar__logout', sidebar) is None,
    "logout must not use a prefetchable client-side navigation or link to login",
)
require(
    'pathname === "/admin/users"' in shell and 'pathname.startsWith("/admin/users/")' not in shell,
    "only the live users list may suppress the preview notice",
)

# Static contract: a private, persistent session store and a same-origin POST
# logout. The container workflow separately exercises the Nginx routes.
for token in (
    "--cookie-refresh=2m", "--cookie-csrf-per-request=true",
    "--cookie-csrf-per-request-limit=5", "--prompt=login",
    "--session-store-type=redis", "--redis-connection-url=redis://session-redis:6379/0",
    "--cookie-name=_charkhoone_admin_session", "logout?id_token_hint={id_token}",
    "OAUTH2_PROXY_REDIS_PASSWORD: ${CHARKHOONE_SESSION_REDIS_PASSWORD:?",
):
    require(token in compose, f"missing session wiring: {token}")
require("--cookie-refresh=1h" not in compose, "hourly refresh is incompatible with five-minute tokens")
redis_block = compose.split("  session-redis:\n", 1)[-1].split("\n  nginx:", 1)[0]
require(
    "ports:" not in redis_block and "admin-session" in redis_block
    and "session-redis-data:/data" in redis_block and "mem_limit: 128m" in redis_block
    and "create_host_path: false" in redis_block and "read_only: true" in redis_block,
    "Redis must use private networking, persistent storage, bounded memory and an existing external config",
)
require("name: charkhoone-admin-session\n    internal: true" in compose, "session network must be internal")
for token in ("CHARKHOONE_SESSION_REDIS_IMAGE=", "CHARKHOONE_SESSION_REDIS_PASSWORD=", "CHARKHOONE_SESSION_REDIS_CONFIG_PATH="):
    require(token in release_env, f"missing session release input: {token}")
require(
    nginx.count("auth_request_set $ck_session_cookie $upstream_http_set_cookie;") == 3
    and nginx.count("add_header Set-Cookie $ck_session_cookie always;") == 3,
    "all admin auth_request routes must relay refreshed session cookies",
)
for token in (
    "location ^~ /oauth2/sign_out", "location = /admin/logout",
    'if ($request_method != POST) { return 405; }',
    'if ($http_origin != "https://$host") { return 403; }',
    "proxy_method GET;", "proxy_pass http://admin-auth:4180/oauth2/sign_out?rd=%2Fadmin%2Flogin;",
    "location = /admin/login", "return 302 /oauth2/start?rd=%2Fadmin;",
):
    require(token in nginx, f"missing gateway session contract: {token}")

if failures:
    for failure in failures:
        print(f"admin release wiring verification failed: {failure}", file=sys.stderr)
    raise SystemExit(1)

print("admin release wiring contract verified")
