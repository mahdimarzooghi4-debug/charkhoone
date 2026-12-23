#!/usr/bin/env python3
"""Read-only admission check for the optional customer OTP deployment.

No Docker writes, no automatic credential generation, and no secret values in
output. Configuration validation does not replace staging acceptance.
"""
import argparse
import base64
import binascii
import re
import sys
from pathlib import Path

REQUIRED = (
    "CHARKHOONE_CUSTOMER_COOKIE_SECRET",
    "CHARKHOONE_CUSTOMER_OIDC_ISSUER",
    "CHARKHOONE_CUSTOMER_WEB_CLIENT_SECRET",
    "CHARKHOONE_OAUTH2_PROXY_IMAGE",
    "CHARKHOONE_OTP_ALLOWED_ROLE_IDS",
    "CHARKHOONE_OTP_APP_CLIENT",
    "CHARKHOONE_OTP_BRIDGE_AUDIENCE",
    "CHARKHOONE_OTP_CONNECTION",
    "CHARKHOONE_OTP_CUSTOMER_ROLE_ID",
    "CHARKHOONE_OTP_EVIDENCE_AUDIENCE",
    "CHARKHOONE_OTP_EVIDENCE_CLIENT",
    "CHARKHOONE_OTP_EVIDENCE_SECRET",
    "CHARKHOONE_OTP_MAC_KEY_BASE64",
    "CHARKHOONE_OTP_MAC_KEY_ID",
    "CHARKHOONE_OTP_PRIVATE_BRIDGE_URL",
    "CHARKHOONE_OTP_PROVIDER_JAR",
    "CHARKHOONE_OTP_SERVICE_CLIENT",
    "CHARKHOONE_OTP_SERVICE_SECRET",
    "CHARKHOONE_OTP_SERVICE_SUBJECT",
    "CHARKHOONE_SMSIR_API_KEY",
    "CHARKHOONE_SMSIR_TEMPLATE_ID",
)


def parse_env_files(paths: list[Path]) -> dict[str, str]:
    """Parse data rather than executing user-controlled shell code."""
    values: dict[str, str] = {}
    for path in paths:
        if not path.is_file():
            raise ValueError(f"Environment file missing: {path}")
        for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            stripped = line.strip()
            if not stripped or stripped.startswith("#"):
                continue
            match = re.fullmatch(r"(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)", stripped)
            if not match:
                raise ValueError(f"Invalid env syntax in {path.name} at line {number}")
            key, value = match.groups()
            value = value.strip()
            if len(value) >= 2 and value[0] == value[-1] and value[0] in ('"', "'"):
                value = value[1:-1]
            values[key] = value
    return values


def validate(values: dict[str, str], artifact: Path | None = None) -> list[str]:
    issues = [f"MISSING {key}" for key in REQUIRED if not values.get(key, "").strip()]
    if values.get("CHARKHOONE_CUSTOMER_OIDC_ISSUER") and not values["CHARKHOONE_CUSTOMER_OIDC_ISSUER"].startswith("https://"):
        issues.append("INVALID CHARKHOONE_CUSTOMER_OIDC_ISSUER (HTTPS required)")
    if values.get("CHARKHOONE_OTP_PRIVATE_BRIDGE_URL") and not values["CHARKHOONE_OTP_PRIVATE_BRIDGE_URL"].startswith("https://"):
        issues.append("INVALID CHARKHOONE_OTP_PRIVATE_BRIDGE_URL (private HTTPS required)")
    mac = values.get("CHARKHOONE_OTP_MAC_KEY_BASE64")
    if mac:
        try:
            if len(base64.b64decode(mac, validate=True)) < 32:
                issues.append("INVALID CHARKHOONE_OTP_MAC_KEY_BASE64 (minimum 256 bits)")
        except (binascii.Error, ValueError):
            issues.append("INVALID CHARKHOONE_OTP_MAC_KEY_BASE64 (not base64)")
    template = values.get("CHARKHOONE_SMSIR_TEMPLATE_ID")
    if template and (not template.isascii() or not template.isdecimal() or int(template) <= 0):
        issues.append("INVALID CHARKHOONE_SMSIR_TEMPLATE_ID (positive integer required)")
    configured_jar = values.get("CHARKHOONE_OTP_PROVIDER_JAR")
    if configured_jar:
        jar = artifact if artifact is not None else Path(configured_jar)
        if not Path(configured_jar).is_absolute():
            issues.append("INVALID CHARKHOONE_OTP_PROVIDER_JAR (absolute path required)")
        elif not jar.is_file() or jar.stat().st_size == 0:
            issues.append("MISSING OTP JAR artifact (build and review before deployment)")
    return issues


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--env-file", action="append", type=Path, required=True,
                        help="Existing runtime env file; repeat to layer files, last takes precedence")
    parser.add_argument("--jar", type=Path,
                        help="Local built artifact before copying to configured deployment path")
    args = parser.parse_args(argv)
    try:
        issues = validate(parse_env_files(args.env_file), args.jar)
    except (OSError, ValueError) as exc:
        print(f"OTP PREFLIGHT BLOCKED: {exc}", file=sys.stderr)
        return 2
    if issues:
        print("OTP PREFLIGHT BLOCKED (no changes made):")
        for issue in issues:
            print(" -", issue)
        return 1
    print("OTP PREFLIGHT CONFIG VALIDATED (no changes made).")
    print("Still required: Keycloak clients/roles, database schema, TLS trust and live SMS checks.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
