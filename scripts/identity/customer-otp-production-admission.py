#!/usr/bin/env python3
"""Read-only comparison of running customer OTP config against live Keycloak.
Run on the operator's server, with an already authenticated local kcadm session.
No secret, role ID, account, token or response body is printed. No changes/SMS.
"""
import argparse
import json
import subprocess
import sys

def run_json(args):
    result = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=False, timeout=30)
    if result.returncode:
        raise RuntimeError("read-only runtime query failed")
    return json.loads(result.stdout)

def env(container):
    values = run_json(["docker", "inspect", "--format", "{{json .Config.Env}}", container])
    return dict(v.split("=", 1) for v in values if "=" in v)

def split(value):
    return {x.strip() for x in (value or "").split(",") if x.strip()}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--api", required=True, help="running CharKhoone API container")
    parser.add_argument("--keycloak", required=True, help="running CharKhoone Keycloak container")
    args = parser.parse_args()
    checks = []
    def check(label, passed):
        checks.append(bool(passed))
        print(f"{'PASS' if passed else 'FAIL'}: {label}")
    try:
        api, kc = env(args.api), env(args.keycloak)
        realm = kc.get("CHARKHOONE_OTP_EVIDENCE_REALM")
        check("configured realm matches API realm", bool(realm) and realm == api.get("IdentityOtp__Realm"))
        check("issuer HTTPS authority matches", api.get("Authentication__Authority", "").rstrip("/") ==
              kc.get("CHARKHOONE_OTP_LOGIN_ISSUER", "").rstrip("/") and
              kc.get("CHARKHOONE_OTP_LOGIN_ISSUER", "").startswith("https://"))
        check("dedicated reverse evidence client matches", bool(kc.get("CHARKHOONE_OTP_EVIDENCE_CLIENT")) and
              kc.get("CHARKHOONE_OTP_EVIDENCE_CLIENT") == api.get("IdentityOtp__EvidenceClient"))
        check("dedicated bridge service identity matches", bool(kc.get("CHARKHOONE_OTP_LOGIN_SERVICE_CLIENT")) and
              kc.get("CHARKHOONE_OTP_LOGIN_SERVICE_CLIENT") == api.get("IdentityOtp__ServiceClient"))
        expected = {"charkhoone-customer-web", "charkhoone-mobile"}
        clients = split(api.get("IdentityOtp__AllowedClients"))
        check("three customer client allowlists agree", expected <= clients and
              clients == split(kc.get("CHARKHOONE_OTP_LOGIN_ALLOWED_CLIENTS")) ==
              split(kc.get("CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS")))
        check("customer API and SPI role allowlists agree", bool(split(api.get("IdentityOtp__AllowedRoleIds"))) and
              split(api.get("IdentityOtp__AllowedRoleIds")) == split(kc.get("CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS")))
        check("customer registration and phone login enabled", kc.get("CHARKHOONE_OTP_REGISTRATION_ENABLED") == "true" and
              kc.get("CHARKHOONE_OTP_PHONE_LOGIN_ENABLED") == "true")
        def get(resource, *opts):
            return run_json(["docker", "exec", args.keycloak, "/opt/keycloak/bin/kcadm.sh", "get",
                             resource, "-r", realm, *opts])
        if not realm:
            raise RuntimeError("realm missing")
        app = kc.get("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT")
        matches = get("clients", "-q", f"clientId={app}", "--fields", "id,clientId")
        if len(matches) != 1 or matches[0].get("clientId") != app:
            raise RuntimeError("application client missing")
        role = get(f"clients/{matches[0]['id']}/roles/customer", "--fields", "id,name")
        role_id = role.get("id")
        check("live customer role ID matches both service policies", bool(role_id) and
              role_id == api.get("IdentityOtp__CustomerRoleId") and
              role_id in split(api.get("IdentityOtp__AllowedRoleIds")) and
              role_id in split(kc.get("CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS")))
        flows = get("authentication/flows", "--fields", "id,alias")
        for client_id in sorted(expected):
            found = get("clients", "-q", f"clientId={client_id}", "--fields",
                        "clientId,enabled,standardFlowEnabled,directAccessGrantsEnabled,implicitFlowEnabled,attributes,authenticationFlowBindingOverrides")
            if len(found) != 1 or found[0].get("clientId") != client_id:
                check(f"{client_id} exists", False)
                continue
            cl = found[0]
            check(f"{client_id} uses code/PKCE, not password or implicit grants",
                  cl.get("enabled") is True and cl.get("standardFlowEnabled") is True and
                  cl.get("directAccessGrantsEnabled") is False and cl.get("implicitFlowEnabled") is False and
                  cl.get("attributes", {}).get("pkce.code.challenge.method") == "S256")
            flow = cl.get("authenticationFlowBindingOverrides", {}).get("browser")
            alias = next((f["alias"] for f in flows if f.get("id") == flow), None)
            if alias is None:
                check(f"{client_id} dedicated OTP flow", False)
                continue
            from urllib.parse import quote
            executions = get(f"authentication/flows/{quote(alias, safe='')}/executions")
            active = [x for x in executions if x.get("requirement") != "DISABLED"]
            check(f"{client_id} dedicated single required OTP execution",
                  len(active) == 1 and active[0].get("providerId") == "charkhoone-otp-login-candidate" and
                  active[0].get("requirement") == "REQUIRED")
        print("Read-only admission comparison only; this does not prove SMS delivery or live login.")
    except (RuntimeError, ValueError, KeyError, TypeError, subprocess.TimeoutExpired, OSError):
        print("BLOCKED: read-only configuration query unavailable; inspect locally without exposing secrets.")
        return 2
    return 0 if all(checks) else 1

if __name__ == "__main__":
    sys.exit(main())
