#!/usr/bin/env python3
"""Read-only, fail-closed inspection of live Keycloak customer client bindings.

Requires an operator-acquired Keycloak Admin API bearer token in an environment
variable. Never prints the token, redirects, authorization headers, secrets or
user records. Does not create/modify any client, account, role or flow.
"""
import argparse
import json
import os
import sys
import urllib.error
import urllib.request
from urllib.parse import quote, urlsplit

CLIENTS = {
    "charkhoone-customer-web": ("https://char-khoone.ir/customer-auth/callback", False),
    "charkhoone-mobile": ("charkhoone://auth/callback", True),
}
OTP_PROVIDER = "charkhoone-otp-login-candidate"


def inspect_clients(clients, flows, executions):
    """Pure checker consuming only selected, non-secret Keycloak metadata."""
    issues = []
    flow_by_id = {flow.get("id"): flow for flow in flows if isinstance(flow, dict)}
    for client_id, (redirect, public) in CLIENTS.items():
        matches = [c for c in clients if c.get("clientId") == client_id]
        if len(matches) != 1:
            issues.append(f"{client_id}: missing or duplicate")
            continue
        client = matches[0]
        if client.get("enabled") is not True or client.get("protocol") != "openid-connect":
            issues.append(f"{client_id}: disabled or non-OIDC")
        if client.get("publicClient") is not public:
            issues.append(f"{client_id}: public/confidential type mismatch")
        if client.get("standardFlowEnabled") is not True or any(
            client.get(name) is not False
            for name in ("implicitFlowEnabled", "directAccessGrantsEnabled", "serviceAccountsEnabled")
        ):
            issues.append(f"{client_id}: unsafe OAuth grant configuration")
        if client.get("redirectUris") != [redirect]:
            issues.append(f"{client_id}: exact callback mismatch or wildcard")
        if client.get("attributes", {}).get("pkce.code.challenge.method") != "S256":
            issues.append(f"{client_id}: PKCE S256 not required")
        overrides = client.get("authenticationFlowBindingOverrides") or {}
        flow_id = overrides.get("browser")
        if not flow_id or flow_id not in flow_by_id:
            issues.append(f"{client_id}: missing client-specific browser flow")
            continue
        flow = flow_by_id[flow_id]
        if flow.get("builtIn") is True or flow.get("alias") == "browser":
            issues.append(f"{client_id}: default realm browser flow is not acceptable")
        items = executions.get(flow.get("alias"), [])
        required = [
            x for x in items if x.get("providerId") == OTP_PROVIDER
            and x.get("requirement") == "REQUIRED"
        ]
        if len(required) != 1:
            issues.append(f"{client_id}: required customer OTP execution missing")
    return issues


def admin_get(base, token, resource):
    request = urllib.request.Request(
        base.rstrip("/") + resource,
        headers={"Authorization": "Bearer " + token, "Accept": "application/json"},
    )
    # Default HTTPS verification is required; redirects to a foreign host are
    # not followed with an administrator credential.
    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, *args, **kwargs):
            return None

    with urllib.request.build_opener(NoRedirect()).open(request, timeout=8) as response:
        if response.status != 200:
            raise RuntimeError("Keycloak API did not return HTTP 200")
        return json.load(response)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--admin-url", required=True,
                        help="HTTPS Keycloak Admin API realm URL, ending in /admin/realms/charkhoone")
    parser.add_argument("--token-env", default="CHARKHOONE_KC_AUDIT_TOKEN",
                        help="Name of an existing environment variable holding the short-lived admin bearer token")
    args = parser.parse_args(argv)
    parsed = urlsplit(args.admin_url)
    if (parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password
            or parsed.query or parsed.fragment or parsed.path.rstrip("/").split("/")[-3:] !=
            ["admin", "realms", "charkhoone"]):
        print("KEYCLOAK ADMISSION BLOCKED: HTTPS realm admin URL required", file=sys.stderr)
        return 2
    token = os.environ.get(args.token_env, "")
    if not token:
        print("KEYCLOAK ADMISSION BLOCKED: audit bearer token not configured", file=sys.stderr)
        return 2
    try:
        base = args.admin_url.rstrip("/")
        # Fetch individual client records only; never request secrets or users.
        clients = []
        for client_id in CLIENTS:
            matches = admin_get(base, token, "/clients?clientId=" + quote(client_id))
            if not isinstance(matches, list):
                raise ValueError("unexpected Keycloak client response")
            for item in matches:
                if item.get("clientId") == client_id:
                    clients.append(admin_get(base, token, "/clients/" + quote(item["id"])))
        flows = admin_get(base, token, "/authentication/flows")
        if not isinstance(flows, list):
            raise ValueError("unexpected Keycloak flow response")
        aliases = {
            flow.get("alias") for flow in flows
            if flow.get("id") in {
                (c.get("authenticationFlowBindingOverrides") or {}).get("browser") for c in clients
            } and flow.get("alias")
        }
        executions = {}
        for alias in aliases:
            value = admin_get(base, token, "/authentication/flows/" + quote(alias, safe="") + "/executions")
            if not isinstance(value, list):
                raise ValueError("unexpected Keycloak execution response")
            executions[alias] = value
        issues = inspect_clients(clients, flows, executions)
    except (urllib.error.URLError, OSError, ValueError, KeyError, RuntimeError):
        print("KEYCLOAK ADMISSION BLOCKED: could not safely read realm configuration", file=sys.stderr)
        return 2
    if issues:
        print("KEYCLOAK CUSTOMER OTP NOT READY (no changes made):")
        for issue in issues:
            print(" -", issue)
        return 1
    print("KEYCLOAK CUSTOMER CLIENT BINDINGS PASS (read-only)")
    print("Still required: authoritative roles/audience, service identity, real SMS, ingress and native/browser E2E.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
