#!/usr/bin/env bash
# Synthetic HTTP contract only. Never contacts a real identity provider.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
image="$(sed -n 's/^NGINX_RUNTIME=//p' "$root/deploy/base-images.lock")"
[[ "$image" =~ @sha256:[0-9a-f]{64}$ ]]
tmp="$(mktemp -d)"
suffix="$$"
network="ck-gateway-test-$suffix"
upstream="ck-gateway-upstream-$suffix"
gateway="ck-gateway-test-$suffix"
cleanup() {
  docker rm -f "$gateway" "$upstream" >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
  rm -rf "$tmp"
}
trap cleanup EXIT
cat > "$tmp/upstream.conf" <<'NGINX'
server {
    listen 4180;
    absolute_redirect off;
    location = /oauth2/auth {
        if ($http_cookie = "fixture=forbidden") { return 403; }
        if ($http_cookie != "fixture=allowed") { return 401; }
        add_header X-Auth-Request-Access-Token "fixture-verified-token" always;
        add_header Set-Cookie "_charkhoone_admin_session=fixture-refreshed; Path=/; Secure; HttpOnly" always;
        return 202;
    }
    location = /oauth2/start {
        return 302 /fixture-provider-login;
    }
    location = /oauth2/sign_out {
        if ($request_method != GET) { return 405; }
        if ($http_cookie != "fixture=allowed") { return 400; }
        if ($http_authorization != "") { return 400; }
        if ($arg_rd != "%2Fadmin%2Flogin") { return 400; }
        add_header Set-Cookie "_charkhoone_admin_session=; Path=/; Max-Age=0; Secure; HttpOnly" always;
        return 302 /admin/login;
    }
    location / { return 404; }
}
server {
    listen 8080;
    listen 3000;
    location / {
        if ($http_authorization != "Bearer fixture-verified-token") { return 403; }
        return 200;
    }
}
NGINX
chmod 644 "$tmp/upstream.conf"
docker network create "$network" >/dev/null
docker run -d --name "$upstream" --network "$network" --network-alias admin-auth --network-alias api --network-alias web \
  -v "$tmp/upstream.conf:/etc/nginx/conf.d/default.conf:ro" "$image" >/dev/null
docker run -d --name "$gateway" --network "$network" -p 127.0.0.1::80 \
  -v "$root/deploy/nginx/charkhoone.conf:/etc/nginx/conf.d/default.conf:ro" "$image" >/dev/null
docker exec "$gateway" nginx -t
addr="$(docker port "$gateway" 80/tcp)"
base="http://$addr"
request() {
  curl --silent --show-error --max-time 5 -H 'Host: admin.example.test' -D "$tmp/headers" -o /dev/null -w '%{http_code}' "$@"
}
for _ in $(seq 1 20); do
  if curl --silent --fail --max-time 2 "$base/admin/login" >/dev/null; then break; fi
  sleep 1
done
[[ "$(request "$base/admin/logout")" == 405 ]]
[[ "$(request -X POST "$base/admin/logout")" == 403 ]]
[[ "$(request -X POST -H 'Origin: https://other.example.test' "$base/admin/logout")" == 403 ]]
[[ "$(request "$base/oauth2/sign_out?rd=/admin/login")" == 404 ]]
[[ "$(request "$base/admin/login")" == 302 ]]
grep -qi '^Location: /oauth2/start?rd=%2Fadmin' "$tmp/headers"
[[ "$(request -X POST -H 'Origin: https://admin.example.test' -H 'Cookie: fixture=allowed' -H 'Authorization: Bearer untrusted' "$base/admin/logout")" == 302 ]]
grep -qi '^Location: /admin/login' "$tmp/headers"
grep -qi '^Set-Cookie: _charkhoone_admin_session=;' "$tmp/headers"
grep -qi '^Cache-Control: no-store' "$tmp/headers"
# No public access to the private authorization or logout endpoints.
[[ "$(request "$base/oauth2/auth")" == 404 ]]
[[ "$(request -X POST -H 'Origin: https://admin.example.test' "$base/oauth2/sign_out")" == 404 ]]
# The gateway must deny the API without authentication and must not promote a
# client-supplied Authorization header into the verified browser session.
[[ "$(request -H 'Authorization: Bearer untrusted' "$base/api/v1/admin/users")" == 401 ]]
[[ "$(request -H 'Cookie: fixture=forbidden' "$base/api/v1/admin/users")" == 403 ]]
[[ "$(request "$base/admin")" == 302 ]]
grep -qi '^Location: /fixture-provider-login' "$tmp/headers"
[[ "$(request -H 'Cookie: fixture=forbidden' "$base/admin/users")" == 403 ]]
# Exercise all three auth_request locations, not just the logout endpoint.
for route in /admin /admin/users /api/v1/admin/users; do
  [[ "$(request -H 'Cookie: fixture=allowed' -H 'Authorization: Bearer untrusted' "$base$route")" == 200 ]]
  grep -qi '^Set-Cookie: _charkhoone_admin_session=fixture-refreshed;' "$tmp/headers"
  grep -qi '^Cache-Control: no-store' "$tmp/headers"
done
echo 'admin gateway synthetic authentication, refresh-header and logout contract passed'
