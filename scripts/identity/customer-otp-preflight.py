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
import zipfile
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
    if configured_jar and Path(configured_jar).is_absolute():
        jar = artifact if artifact is not None else Path(configured_jar)
        if jar.is_file() and jar.stat().st_size:
            try:
                with zipfile.ZipFile(jar) as archive:
                    names = set(archive.namelist())
                    providers = (
                        "META-INF/services/org.keycloak.authentication.AuthenticatorFactory",
                        "META-INF/services/org.keycloak.services.resource.RealmResourceProviderFactory",
                        "META-INF/services/org.keycloak.authentication.RequiredActionFactory",
                        "META-INF/services/org.keycloak.protocol.ProtocolMapper",
                    )
                    if any(name not in names for name in providers) or not any(
                        name.endswith("/OtpLoginAuthenticator.class") for name in names
                    ):
                        issues.append("INVALID OTP JAR (missing required SPI registrations/classes)")
            except (OSError, zipfile.BadZipFile):
                issues.append("INVALID OTP JAR (not a readable Java archive)")
    return issues


MOBILE_PUBLIC_CONFIG = (
    "EXPO_PUBLIC_CHARKHOONE_API_BASE_URL",
    "EXPO_PUBLIC_CHARKHOONE_OIDC_ISSUER",
    "EXPO_PUBLIC_CHARKHOONE_OIDC_CLIENT_ID",
    "EXPO_PUBLIC_CHARKHOONE_OIDC_AUDIENCE",
)


def validate_mobile(values: dict[str, str], mobile: dict[str, str],
                    overlays: list[Path]) -> list[str]:
    """Static admission only; Keycloak client/flow still needs live review."""
    issues = [f"MISSING {key}" for key in MOBILE_PUBLIC_CONFIG
              if not mobile.get(key, "").strip()]
    if mobile.get("EXPO_PUBLIC_CHARKHOONE_OIDC_CLIENT_ID") and (
        mobile["EXPO_PUBLIC_CHARKHOONE_OIDC_CLIENT_ID"] != "charkhoone-mobile"
    ):
        issues.append("INVALID mobile OIDC client (expected dedicated public client)")
    for name in ("EXPO_PUBLIC_CHARKHOONE_API_BASE_URL",
                 "EXPO_PUBLIC_CHARKHOONE_OIDC_ISSUER"):
        value = mobile.get(name, "")
        if value and not value.startswith("https://"):
            issues.append(f"INVALID {name} (HTTPS required)")
    if mobile.get("EXPO_PUBLIC_CHARKHOONE_OIDC_ISSUER") and (
        mobile["EXPO_PUBLIC_CHARKHOONE_OIDC_ISSUER"] !=
        values.get("CHARKHOONE_CUSTOMER_OIDC_ISSUER")
    ):
        issues.append("MISMATCH mobile and web identity issuer")
    if mobile.get("EXPO_PUBLIC_CHARKHOONE_API_BASE_URL") and (
        mobile["EXPO_PUBLIC_CHARKHOONE_API_BASE_URL"].rstrip("/") !=
        "https://char-khoone.ir"
    ):
        issues.append("INVALID mobile API origin (release origin required)")
    required_overlay_names = {
        "compose.customer-otp-mobile.yaml",
        "keycloak/compose.customer-otp-mobile.yaml",
    }
    for overlay_name in sorted(required_overlay_names):
        if not any(str(path).replace("\\\\", "/").endswith(
                "deploy/" + overlay_name) for path in overlays):
            issues.append(f"MISSING mobile overlay {overlay_name}")
    for path in overlays:
        if not path.is_file():
            issues.append(f"MISSING mobile overlay file {path}")
            continue
        overlay = path.read_text(encoding="utf-8")
        if "charkhoone-mobile" not in overlay or "charkhoone-customer-web" not in overlay:
            issues.append(f"INVALID mobile admission allowlist in {path.name}")
    return issues


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--env-file", action="append", type=Path, required=True,
                        help="Existing runtime env file; repeat to layer files, last takes precedence")
    parser.add_argument("--jar", type=Path,
                        help="Local built artifact before copying to configured deployment path")
    parser.add_argument("--mobile-env-file", type=Path,
                        help="Public, non-secret Expo build config for tenant app")
    parser.add_argument("--mobile-overlay", action="append", type=Path, default=[],
                        help="Both customer-otp-mobile compose overlays; repeat twice")
    args = parser.parse_args(argv)
    try:
        values = parse_env_files(args.env_file)
        issues = validate(values, args.jar)
        if args.mobile_env_file:
            issues.extend(validate_mobile(values,
                parse_env_files([args.mobile_env_file]), args.mobile_overlay))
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
    if args.mobile_env_file:
        print("Mobile remains pending: public Keycloak client, PKCE S256, exact callback, client-only OTP flow and device QA.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
