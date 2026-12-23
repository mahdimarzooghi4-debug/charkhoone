#!/usr/bin/env python3
"""Read-only admission of the EXACT release and Keycloak Compose file stacks.

No 'up', 'down', 'restart', Keycloak writes, SMS or secret disclosure. The
operator must supply the already-active compose files (including local
overrides) in their original order, then append the official customer OTP
overlays. Do not treat this as approval to deploy.
"""
import argparse
import subprocess
import sys
from pathlib import Path


RELEASE_OVERLAY = "deploy/compose.customer-otp.yaml"
RELEASE_MOBILE_OVERLAY = "deploy/compose.customer-otp-mobile.yaml"
IDENTITY_OVERLAY = "deploy/keycloak/compose.customer-otp.yaml"
IDENTITY_MOBILE_OVERLAY = "deploy/keycloak/compose.customer-otp-mobile.yaml"


def checked_files(paths: list[Path], label: str) -> list[Path]:
    if not paths:
        raise ValueError(f"{label} compose stack is required")
    result = []
    for path in paths:
        if not path.is_file():
            raise ValueError(f"{label} compose file missing: {path}")
        result.append(path.resolve())
    if len(set(result)) != len(result):
        raise ValueError(f"{label} compose stack contains duplicate files")
    return result


def build_commands(
    root: Path,
    release_files: list[Path],
    identity_files: list[Path],
    release_env: list[Path],
    identity_env: list[Path],
    mobile: bool,
) -> list[list[str]]:
    root = root.resolve()
    expected = (
        RELEASE_OVERLAY, IDENTITY_OVERLAY,
        *((RELEASE_MOBILE_OVERLAY, IDENTITY_MOBILE_OVERLAY) if mobile else ()),
    )
    for relative in expected:
        if not (root / relative).is_file():
            raise ValueError(f"official OTP overlay missing: {relative}")
    if not release_env or not identity_env:
        raise ValueError("both release and Keycloak environment file sets are required")
    for path in [*release_env, *identity_env]:
        if not path.is_file():
            raise ValueError(f"environment file missing: {path}")

    release = checked_files(release_files, "release")
    identity = checked_files(identity_files, "Keycloak")
    # Require the known production base file; all operator-selected overrides
    # retain their original ordering before the optional OTP overlays.
    if (root / "deploy/compose.release.yaml").resolve() not in release:
        raise ValueError("release stack must include deploy/compose.release.yaml")
    if (root / "deploy/keycloak/compose.identity.yaml").resolve() not in identity:
        raise ValueError("Keycloak stack must include deploy/keycloak/compose.identity.yaml")
    officially = {(root / relative).resolve() for relative in expected}
    if any(path in officially for path in [*release, *identity]):
        raise ValueError("do not pass OTP overlays as base compose files; they are appended automatically")

    def command(files: list[Path], envs: list[Path], additions: list[str], project_directory: Path) -> list[str]:
        command = ["docker", "compose", "--project-directory", str(project_directory)]
        for env in envs:
            command.extend(["--env-file", str(env.resolve())])
        for file in files:
            command.extend(["-f", str(file)])
        for overlay in additions:
            command.extend(["-f", str(root / overlay)])
        return command + ["config", "--quiet"]

    return [
        command(release, release_env, [
            RELEASE_OVERLAY, *([RELEASE_MOBILE_OVERLAY] if mobile else [])
        ], root / "deploy"),
        command(identity, identity_env, [
            IDENTITY_OVERLAY, *([IDENTITY_MOBILE_OVERLAY] if mobile else [])
        ], root / "deploy/keycloak"),
    ]


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--release-compose", type=Path, action="append", required=True,
                        help="Base release compose files and live overrides, in exact order")
    parser.add_argument("--identity-compose", type=Path, action="append", required=True,
                        help="Base Keycloak compose files and live overrides, in exact order")
    parser.add_argument("--release-env", type=Path, action="append", required=True)
    parser.add_argument("--identity-env", type=Path, action="append", required=True)
    parser.add_argument("--mobile", action="store_true", help="Include both tenant mobile OTP overlays")
    args = parser.parse_args(argv)
    try:
        commands = build_commands(args.root, args.release_compose, args.identity_compose,
                                  args.release_env, args.identity_env, args.mobile)
    except ValueError as exc:
        print(f"OTP COMPOSE ADMISSION BLOCKED: {exc}", file=sys.stderr)
        return 2
    for label, command in zip(("release", "Keycloak"), commands):
        try:
            subprocess.run(command, check=True, stdout=subprocess.DEVNULL,
                           stderr=subprocess.DEVNULL, timeout=30)
        except (OSError, subprocess.SubprocessError):
            print(f"OTP COMPOSE ADMISSION FAILED: {label} stack cannot be rendered.",
                  file=sys.stderr)
            print("No changes were made. Check missing secrets, file paths and Compose network references.",
                  file=sys.stderr)
            return 1
        print(f"OTP COMPOSE {label}: syntax/config render PASS (no changes made)")
    print("NOT verified: live clients, roles, database grants/schema, private TLS, gateway routing, SMS or device auth.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
