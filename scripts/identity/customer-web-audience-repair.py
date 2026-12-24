#!/usr/bin/env python3
"""Read-only by default. Exact dedicated customer-web client only.
No tokens, cookies, client secrets, subjects, realm config, or raw admin output.
--apply creates a single dedicated mapper only when absent; explicit operator approval required.
--rollback removes only that exact mapper after confirming its exact config.
Uses existing authenticated kcadm session inside the Charkhoone container.
"""
import argparse
import json
import subprocess
import sys
import urllib.parse

CONTAINER = "charkhoone-identity-keycloak-1"
REALM = "charkhoone"
CLIENT = "charkhoone-customer-web"
API = "charkhoone-api"
BRIDGE = "charkhoone-otp-bridge"
NAME = "charkhoone-api customer web access-token audience"
MAPPER = {"name": NAME, "protocol": "openid-connect", "protocolMapper": "oidc-audience-mapper",
          "consentRequired": False, "config": {"included.custom.audience": API,
                                                "access.token.claim": "true", "id.token.claim": "false",
                                                "lightweight.claim": "true"}}

def cli(*args, body=None):
    cmd = ["docker", "exec"] + (["-i"] if body is not None else []) + [
        CONTAINER, "/opt/keycloak/bin/kcadm.sh", *args, "-r", REALM]
    if body is not None:
        cmd += ["-f", "-"]
    result = subprocess.run(cmd, input=json.dumps(body) if body is not None else None,
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=30)
    if result.returncode:
        raise RuntimeError("kcadm operation failed")
    return result.stdout

def get(path, *args):
    return json.loads(cli("get", path, *args))

def target(m):
    if m.get("protocolMapper") != "oidc-audience-mapper":
        return None
    c = m.get("config", {})
    # Keycloak prioritizes the client audience even when it is an empty
    # string; do not treat an empty client-audience key as a custom audience.
    client_audience = c.get("included.client.audience")
    return client_audience if client_audience is not None else c.get("included.custom.audience")

def granted(m, lightweight):
    c = m.get("config", {})
    return target(m) == API and c.get("access.token.claim") == "true" and (
        not lightweight or c.get("lightweight.claim") == "true")

def exact(m):
    c=m.get("config", {})
    # Keycloak may canonicalize its representation and add built-in mapper
    # keys. Check only the exact semantic identity and required token flags;
    # reject an alternate configured audience, even with our unique name.
    return (m.get("name") == NAME and m.get("protocol") == MAPPER["protocol"] and
            m.get("protocolMapper") == MAPPER["protocolMapper"] and target(m)==API and
            c.get("included.custom.audience") in (None, API) and
            c.get("included.client.audience") in (None, API) and
            c.get("access.token.claim")=="true" and c.get("id.token.claim","false")=="false" and
            c.get("lightweight.claim")=="true")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode=parser.add_mutually_exclusive_group()
    mode.add_argument("--apply", action="store_true")
    mode.add_argument("--rollback", action="store_true")
    args=parser.parse_args()
    matches=get("clients", "-q", f"clientId={CLIENT}", "--fields", "id,clientId,enabled,publicClient,attributes")
    if len(matches)!=1 or matches[0].get("clientId")!=CLIENT or not matches[0].get("enabled") or matches[0].get("publicClient"):
        raise RuntimeError("unexpected client")
    app=get("clients","-q",f"clientId={API}","--fields","id,clientId")
    if len(app)!=1 or app[0].get("clientId")!=API:
        raise RuntimeError("unexpected API client")
    cl=matches[0]
    cid=cl["id"]
    path=f"clients/{cid}/protocol-mappers/models"
    direct=get(path)
    default=get(f"clients/{cid}/default-client-scopes","--fields","id,name")
    optional=get(f"clients/{cid}/optional-client-scopes","--fields","id,name")
    # OAuth2 Proxy requests openid profile. Default scopes and explicitly selected
    # profile/openid optional scopes are the only ones relevant to this request.
    applied={s["id"]:s for s in default+ [s for s in optional if s.get("name") in ("openid","profile")]}
    scoped=[m for sid in applied for m in get(f"client-scopes/{sid}/protocol-mappers/models")]
    attrs=cl.get("attributes") or {}
    lightweight=str(attrs.get("client.use.lightweight.access.token.enabled","false")).lower()=="true"
    # Only boolean/count output; never display config, identifiers or tokens.
    print("CLIENT_CONFIDENTIAL_ENABLED=YES")
    print("LIGHTWEIGHT_ACCESS_TOKEN="+("YES" if lightweight else "NO"))
    print("DIRECT_API_MAPPER_COUNT="+str(sum(target(m)==API for m in direct)))
    print("SELECTED_SCOPE_API_MAPPER_COUNT="+str(sum(target(m)==API for m in scoped)))
    print("DIRECT_API_ACCESS_TOKEN_MAPPER="+("YES" if any(granted(m,lightweight) for m in direct) else "NO"))
    print("SELECTED_SCOPE_API_ACCESS_TOKEN_MAPPER="+("YES" if any(granted(m,lightweight) for m in scoped) else "NO"))
    named=[m for m in direct if m.get("name")==NAME]
    if len(named)>1 or (named and not exact(named[0])):
        raise RuntimeError("named mapper collision")
    if any(target(m)==BRIDGE and (m.get("config",{}).get("access.token.claim")=="true" or m.get("config",{}).get("lightweight.claim")=="true") for m in direct+scoped):
        raise RuntimeError("bridge audience appears in selected mapper policy")
    if args.rollback:
        if named:
            cli("delete",f"{path}/{named[0]['id']}")
            assert not any(m.get("name")==NAME for m in get(path))
            print("ROLLED_BACK_DEDICATED_MAPPER_ONLY")
        else: print("ROLLBACK_NO_CHANGE")
        return
    # Direct mapping removes reliance on scope membership or an optional scope.
    # Require both access-token forms; a client policy may select lightweight
    # access tokens even when the client's default attribute is false.
    if any(granted(m,True) for m in direct):
        print("PLAN=NO_CHANGE_DIRECT_CONFIGURATION_PRESENT; obtain a fresh customer session and verify actual token")
        return
    if named:
        raise RuntimeError("unexpected named mapper state")
    print("PLAN=CREATE_ONE_DIRECT_CUSTOMER_WEB_API_AUDIENCE_MAPPER")
    if not args.apply:
        print("READ_ONLY_NO_CHANGE");return
    cli("create",path,body=MAPPER)
    observed=[m for m in get(path) if m.get("name")==NAME]
    if len(observed)!=1 or not exact(observed[0]):
        raise RuntimeError("post-write verification failed")
    print("APPLIED_AND_VERIFIED_ONE_DIRECT_MAPPER; refresh only customer session, no restart")
if __name__=="__main__":
    try: main()
    except (RuntimeError, ValueError, KeyError, TypeError, subprocess.SubprocessError, AssertionError):
        print("BLOCKED: query, policy or verification failed; no raw output printed; inspect before retry.")
        sys.exit(2)
