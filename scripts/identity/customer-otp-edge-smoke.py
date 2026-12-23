#!/usr/bin/env python3
"""Read-only public-edge smoke test for the Charkhoone customer OTP gateway.

Only GETs fixed URLs, sends no cookies, credentials, codes or personal data,
does not follow redirects, and never calls the SMS issuer. Intended for an
authorized staging environment after the customer OTP overlay is deployed.
"""
import argparse
import http.client
import sys
from urllib.parse import urlsplit


def check_response(path: str, status: int, location: str | None,
                   expected_authority: str) -> str | None:
    if path == "/login":
        return None if status == 200 else "login page unavailable"
    if path == "/customer-auth/auth":
        return None if status == 404 else "internal authentication endpoint publicly exposed"
    if path in ("/customer-auth/start?rd=%2Fuser%2Fhome", "/user/home"):
        if status not in (302, 303):
            return "customer authentication gateway not redirecting unauthenticated visitors"
        if not location:
            return "authentication redirect missing"
        target = urlsplit(location)
        issuer = urlsplit(expected_authority)
        # Relative customer login redirects and absolute redirects to the
        # reviewed realm issuer are permitted. An arbitrary host is not.
        if not target.scheme and not target.netloc:
            return None if location.startswith("/customer-auth/") else "unexpected relative redirect"
        if target.scheme != "https" or target.netloc != issuer.netloc:
            return "authentication redirect leaves trusted issuer"
        return None
    raise ValueError("unexpected path")


def probe(origin: str, issuer: str, timeout: float) -> list[str]:
    parsed = urlsplit(origin)
    if parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password or (
        parsed.path not in ("", "/") or parsed.query or parsed.fragment
    ):
        raise ValueError("origin must be an HTTPS origin without credentials or path")
    authority = urlsplit(issuer)
    if authority.scheme != "https" or not authority.hostname or authority.username or authority.password:
        raise ValueError("issuer must be an HTTPS URL without credentials")
    paths = (
        "/login",
        "/customer-auth/auth",
        "/customer-auth/start?rd=%2Fuser%2Fhome",
        "/user/home",
    )
    failures = []
    for path in paths:
        conn = http.client.HTTPSConnection(parsed.hostname, parsed.port, timeout=timeout)
        try:
            conn.request("GET", path, headers={"Accept": "text/html", "User-Agent": "CharkhooneOtpReadOnlySmoke/1"})
            response = conn.getresponse()
            location = response.getheader("Location")
            problem = check_response(path, response.status, location, issuer)
            if problem:
                failures.append(f"{path}: {problem} (HTTP {response.status})")
            response.read(0)
        except (OSError, http.client.HTTPException):
            failures.append(f"{path}: connection failed")
        finally:
            conn.close()
    return failures


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--origin", required=True, help="Reviewed HTTPS staging origin")
    parser.add_argument("--issuer", required=True, help="Reviewed HTTPS Keycloak realm issuer")
    parser.add_argument("--timeout", type=float, default=5.0)
    args = parser.parse_args()
    if not 0 < args.timeout <= 15:
        parser.error("timeout must be between 0 and 15 seconds")
    try:
        problems = probe(args.origin, args.issuer, args.timeout)
    except ValueError as exc:
        print(f"OTP EDGE SMOKE BLOCKED: {exc}", file=sys.stderr)
        return 2
    if problems:
        print("OTP EDGE SMOKE FAILED:")
        for problem in problems:
            print(" -", problem)
        return 1
    print("OTP EDGE SMOKE PASSED: login, gateway redirects and private auth path.")
    print("NOT verified: SMS delivery, OTP verification, Keycloak account roles or mobile app callback.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
