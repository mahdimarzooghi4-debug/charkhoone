#!/usr/bin/env python3
"""Verify the captured Keycloak theme; never fetch or distribute font assets."""
from __future__ import annotations

import argparse
import hashlib
import re
import shutil
import tempfile
from pathlib import Path

SOURCE = Path(__file__).resolve().parents[2] / "deploy/keycloak/themes/charkhoone-login"


def manifest() -> dict[str, str]:
    result = {}
    for line in (SOURCE / "SHA256SUMS").read_text(encoding="ascii").splitlines():
        digest, name = line.split("  ", 1)
        if not re.fullmatch(r"[a-f0-9]{64}", digest) or not name.startswith("login/") or ".." in Path(name).parts or name in result:
            raise ValueError("invalid or duplicate manifest entry")
        result[name] = digest
    if len(result) != 15 or len([p for p in result if p.startswith("login/resources/fonts/")]) != 3:
        raise ValueError("unexpected manifest inventory")
    return result


def verify(root: Path, expected: dict[str, str]) -> None:
    if root.is_symlink() or not (root / "login").is_dir():
        raise ValueError("theme root missing or symlinked")
    actual = set()
    for path in (root / "login").rglob("*"):
        if path.is_symlink():
            raise ValueError(f"symlink prohibited: {path.relative_to(root)}")
        if path.is_file():
            actual.add(path.relative_to(root).as_posix())
        elif not path.is_dir():
            raise ValueError(f"unexpected file type: {path.relative_to(root)}")
    if (root / "login").is_symlink():
        raise ValueError("login directory is symlinked")
    if actual != set(expected):
        raise ValueError(f"inventory mismatch: missing={sorted(set(expected) - actual)}, extra={sorted(actual - set(expected))}")
    for name, digest in expected.items():
        if hashlib.sha256((root / name).read_bytes()).hexdigest() != digest:
            raise ValueError(f"SHA-256 mismatch: {name}")


def source_manifest(expected: dict[str, str]) -> dict[str, str]:
    return {name: digest for name, digest in expected.items() if not name.startswith("login/resources/fonts/")}


def prepare(font_dir: Path, destination: Path, expected: dict[str, str]) -> None:
    verify(SOURCE, source_manifest(expected))
    if not destination.is_absolute() or destination.exists() or destination.is_symlink() or not destination.parent.is_dir():
        raise ValueError("destination must be an absolute, new path under an existing directory")
    if destination.resolve().is_relative_to(SOURCE.resolve()):
        raise ValueError("runtime assets must remain outside the source tree")
    if font_dir.is_symlink() or not font_dir.is_dir():
        raise ValueError("approved font directory is missing or symlinked")
    with tempfile.TemporaryDirectory(prefix=".charkhoone-theme-", dir=destination.parent) as tmp:
        staged = Path(tmp) / "theme"
        staged.mkdir(mode=0o755)
        for name, digest in expected.items():
            src = font_dir / Path(name).name if name.startswith("login/resources/fonts/") else SOURCE / name
            if src.is_symlink() or not src.is_file():
                raise ValueError(f"missing or symlinked asset: {name}")
            data = src.read_bytes()
            if hashlib.sha256(data).hexdigest() != digest:
                raise ValueError(f"SHA-256 mismatch: {name}")
            target = staged / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            target.chmod(0o644)
        for directory in staged.rglob("*"):
            if directory.is_dir():
                directory.chmod(0o755)
        verify(staged, expected)
        # Exclusive destination creation: do not replace even an empty existing directory.
        destination.mkdir(mode=0o755)
        try:
            (staged / "login").rename(destination / "login")
        except Exception:
            destination.rmdir()
            raise


def self_test(expected: dict[str, str]) -> None:
    def must_reject(action):
        try:
            action()
        except ValueError:
            return
        raise AssertionError("invalid fixture was accepted")

    verify(SOURCE, source_manifest(expected))
    # The existing Persian-branded theme deliberately supplies Persian labels
    # even when Keycloak falls back to its English or default message bundle.
    labels = {
        "restartLoginTooltip": "شروع دوباره ورود",
        "reauthenticate": "برای ادامه، لطفاً دوباره وارد شوید.",
    }
    for bundle in ("messages.properties", "messages_en.properties", "messages_fa.properties"):
        lines = (SOURCE / "login/messages" / bundle).read_text(encoding="utf-8").splitlines()
        for key, value in labels.items():
            assert [line for line in lines if line.startswith(key + "=")] == [key + "=" + value]
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        copy = root / "source"
        shutil.copytree(SOURCE / "login", copy / "login")
        verify(copy, source_manifest(expected))
        must_reject(lambda: verify(copy, expected))
        first = copy / "login/theme.properties"
        original = first.read_bytes()
        first.write_bytes(original + b"\n")
        must_reject(lambda: verify(copy, source_manifest(expected)))
        first.write_bytes(original)
        (copy / "login/extra.txt").write_text("unexpected")
        must_reject(lambda: verify(copy, source_manifest(expected)))
        (copy / "login/extra.txt").unlink()
        first.unlink()
        first.symlink_to(SOURCE / "login/theme.properties")
        must_reject(lambda: verify(copy, source_manifest(expected)))
        fonts = root / "fonts"
        fonts.mkdir()
        dst = root / "runtime"
        must_reject(lambda: prepare(fonts, dst, expected))
        assert not dst.exists()
        for name in expected:
            if name.startswith("login/resources/fonts/"):
                (fonts / Path(name).name).write_bytes(b"not an approved font")
        must_reject(lambda: prepare(fonts, dst, expected))
        assert not dst.exists()
        # Synthetic font fixture validates assembly mechanics only, not font provenance.
        fixture = {name: hashlib.sha256(b"fixture").hexdigest() if name.startswith("login/resources/fonts/") else digest for name, digest in expected.items()}
        for name in fixture:
            if name.startswith("login/resources/fonts/"):
                (fonts / Path(name).name).write_bytes(b"fixture")
        prepare(fonts, dst, fixture)
        verify(dst, fixture)
        must_reject(lambda: prepare(fonts, dst, fixture))
        must_reject(lambda: verify(dst, expected))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--source", action="store_true")
    mode.add_argument("--runtime-root", type=Path)
    mode.add_argument("--prepare", type=Path, metavar="NEW_ABSOLUTE_DIRECTORY")
    mode.add_argument("--self-test", action="store_true")
    parser.add_argument("--font-dir", type=Path)
    args = parser.parse_args()
    if (args.font_dir is not None) != (args.prepare is not None):
        parser.error("--font-dir is required only with --prepare")
    expected = manifest()
    try:
        if args.source:
            verify(SOURCE, source_manifest(expected))
            print("12 captured source assets verified; runtime fonts not claimed")
        elif args.runtime_root:
            verify(args.runtime_root, expected)
            print("15 runtime assets verified; licensing and live acceptance not claimed")
        elif args.prepare:
            prepare(args.font_dir, args.prepare, expected)
            print("15 assets prepared in new directory; no deployment performed")
        else:
            self_test(expected)
            print("theme source and assembly negative/positive fixture tests passed")
    except (OSError, ValueError) as error:
        parser.exit(1, f"theme verification failed: {error}\n")


if __name__ == "__main__":
    main()
