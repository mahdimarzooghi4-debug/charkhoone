#!/usr/bin/env python3
"""Offline, read-only acceptance manifest. Never connects to a server, deploys or grants access."""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
import sys
from pathlib import Path

BASELINE_SHA = "4ad3b91c651fbabf22bbbe27e9cb50c6f87457bf"
BASELINE_MIGRATIONS = 60
MIGRATION_ROOT = "src/Charkhoone.Infrastructure/Persistence/Migrations/"
MIGRATION_FILE = re.compile(r"^(\d{14}_[A-Za-z0-9_]+)\.cs$")
EXACT_SHA = re.compile(r"^[a-f0-9]{40}$")
WORKFLOWS = (
    "ci", "container-images", "mobile-export-build",
    "repository-governance", "supply-chain-evidence",
)
REPOSITORY = "mahdimarzooghi4-debug/charkhoone"
RUNTIME_CODES = {
    "application_function_owner", "application_table_owner",
    "application_table_trigger_privilege", "application_table_truncate_privilege",
    "database_create_privilege", "database_owner", "public_schema_create_privilege",
    "public_schema_owner", "role_bypass_rls", "role_create_db", "role_create_role",
    "role_replication", "role_superuser",
}
GRANT_CODES = {
    "acceptance_required_objects_missing", "acceptance_required_table_privileges_missing",
    "acceptance_required_column_privileges_missing", "acceptance_forbidden_table_privileges",
    "acceptance_forbidden_column_privileges", "disabled_payment_tables_access",
}
FLAG_PATTERNS = (
    re.compile(r'GetValue<bool>\(\s*"([A-Za-z0-9:_]+)"\s*\)'),
    re.compile(r'(?:process\.env\.|System\.getenv\(\s*")(CHARKHOONE_[A-Z0-9_]+)'),
)
RELEASE_INPUTS = (
    "deploy/compose.release.yaml", "deploy/release.env.example",
    "deploy/nginx/charkhoone.conf",
    ".github/workflows/charkhoone-dedicated-server-release-bundle.yml",
    ".github/workflows/android-otp-candidate.yml",
    "scripts/database/runtime-role-audit.sql",
    "scripts/database/verify-runtime-role.py",
    "scripts/database/acceptance-release-grants-audit.sql",
)


class Invalid(ValueError):
    pass


def git(repo: Path, *args: str, check: bool = True) -> bytes:
    # No fetch, checkout, branch, or mutation: these are local object reads only.
    run = subprocess.run(["git", "-C", str(repo), *args], stdout=subprocess.PIPE,
                         stderr=subprocess.DEVNULL, check=False)
    if check and run.returncode:
        raise Invalid(f"local git object check failed: {args[0]}")
    return run.stdout


def require_commit(repo: Path, name: str) -> str:
    if not EXACT_SHA.fullmatch(name):
        raise Invalid("a full lowercase 40-character commit SHA is required")
    actual = git(repo, "rev-parse", "--verify", name + "^{commit}").decode().strip()
    if actual != name:
        raise Invalid("the supplied SHA is not the exact local commit")
    return actual


def digest(content: bytes) -> str:
    return hashlib.sha256(content).hexdigest()


def object_bytes(repo: Path, sha: str, path: str) -> bytes:
    return git(repo, "show", f"{sha}:{path}")


def tree_paths(repo: Path, sha: str, root: str = "") -> list[str]:
    args = ("ls-tree", "-r", "-z", "--name-only", sha)
    raw = git(repo, *args, "--", root) if root else git(repo, *args)
    return [p.decode("utf-8") for p in raw.split(b"\0") if p]


def migration_history(repo: Path, sha: str) -> list[dict]:
    paths = set(tree_paths(repo, sha, MIGRATION_ROOT))
    matches: list[dict] = []
    for path in sorted(paths):
        found = MIGRATION_FILE.fullmatch(path.removeprefix(MIGRATION_ROOT))
        if not found:
            continue
        migration = found.group(1)
        sources = [path]
        designer = path[:-3] + ".Designer.cs"
        if designer in paths:
            sources.append(designer)
        data = [object_bytes(repo, sha, source) for source in sources]
        # A standalone migration carries the attribute; generated migrations carry
        # it in Designer.cs. Do not count unrelated source files or the snapshot.
        attributes = re.findall(rb'\[\s*Migration\s*\(\s*"([^"]+)"\s*\)\s*\]', b"\n".join(data))
        if attributes != [migration.encode("ascii")]:
            raise Invalid(f"missing or mismatched migration attribute: {migration}")
        matches.append({
            "id": migration,
            "sources": [{"path": p, "sha256": digest(blob)} for p, blob in zip(sources, data)],
        })
    ids = [row["id"] for row in matches]
    if not ids or len(ids) != len(set(ids)) or ids != sorted(ids):
        raise Invalid("empty, duplicate or unordered repository migration history")
    return matches


def history_hash(ids: list[str]) -> str:
    return digest(("\n".join(ids) + "\n").encode("utf-8"))


def changed_paths(repo: Path, baseline: str, candidate: str) -> list[tuple[str, str]]:
    fields = git(repo, "diff", "--name-status", "--no-renames", "-z",
                 baseline, candidate, "--").split(b"\0")
    if fields[-1] != b"" or (len(fields) - 1) % 2:
        raise Invalid("unexpected git diff shape")
    result = []
    for status, path in zip(fields[0:-1:2], fields[1:-1:2]):
        result.append((status.decode("ascii"), path.decode("utf-8")))
    return result


def review_grant_sql(sql: str) -> None:
    # Conservative trip-wire, not a SQL proof. Every changed grant still needs
    # review and actual restricted-role checks on a disposable restored database.
    stripped = re.sub(r"/\*.*?\*/|--[^\n]*", "", sql, flags=re.S)
    for statement in re.findall(r"\bGRANT\s+([^;]+);", stripped, re.I | re.S):
        if re.search(
            r"^\s*ALL\b|\bON\s+ALL\b|\bWITH\s+GRANT\s+OPTION\b|"
            r"\bTO\s+PUBLIC\b|\b(?:DELETE|TRUNCATE|TRIGGER|CREATE)\b",
            statement, re.I,
        ):
            raise Invalid("changed grant SQL contains a prohibited broad/mutating privilege")
        if re.search(r"\b(?:approved_payment_execution_claims|provider_payment_account_registry_key|provider_payment_accounts|provider_payment_account_bindings|monthly_payment_leg_plans|monthly_payment_legs)\b", statement, re.I):
            raise Invalid("disabled payment execution/account tables must not receive runtime grants in this release")
        # Operational grant files address the already-reviewed runtime role, not
        # a hard-coded superuser or unknown external role.
        if re.search(r'\bTO\s+:"app_role"\s*$', statement, re.I) is None:
            raise Invalid("changed grant SQL must target only the app_role psql variable")


def flag_names(data: bytes) -> set[str]:
    value = data.decode("utf-8", errors="ignore")
    return {m.group(1) for pattern in FLAG_PATTERNS for m in pattern.finditer(value)}


def build_source_manifest(repo: Path, baseline: str, candidate: str,
                          baseline_count: int) -> dict:
    require_commit(repo, baseline)
    require_commit(repo, candidate)
    ancestor = subprocess.run(["git", "-C", str(repo), "merge-base", "--is-ancestor",
                               baseline, candidate], stdout=subprocess.DEVNULL,
                              stderr=subprocess.DEVNULL, check=False)
    if ancestor.returncode:
        raise Invalid("candidate is not a descendant of the exact live baseline")
    before = migration_history(repo, baseline)
    after = migration_history(repo, candidate)
    if len(before) != baseline_count:
        raise Invalid(f"repository baseline migration count differs from reviewed {baseline_count}")
    # Compare *all* historical source digests, not just IDs. Never silently edit
    # a migration already applied on the dedicated VPS.
    if after[:len(before)] != before:
        raise Invalid("candidate edits, removes, or inserts before an already applied migration")
    paths = changed_paths(repo, baseline, candidate)
    candidate_paths = set(tree_paths(repo, candidate))
    grant_changes = []
    runtime_inputs = []
    new_names: set[str] = set()
    removed_names: set[str] = set()
    for status, path in paths:
        is_grants = path.startswith("deploy/") and path.endswith("-grants.sql")
        if is_grants:
            if status != "A" and status != "M":
                raise Invalid(f"grant file removed or unsupported change: {path}")
            data = object_bytes(repo, candidate, path)
            review_grant_sql(data.decode("utf-8"))
            grant_changes.append({"path": path, "change": status, "sha256": digest(data),
                                  "approval": "individual_review_and_post_grant_audit_required"})
        if path.startswith(("deploy/", ".github/workflows/")) or path.endswith("/Dockerfile"):
            runtime_inputs.append({
                "path": path, "change": status,
                "sha256": digest(object_bytes(repo, candidate, path)) if path in candidate_paths else None,
            })
        # Inventory only recognizable flag names; do not output any actual values.
        if path.startswith(("src/", "apps/web/", "deploy/keycloak/")) and path.endswith((".cs", ".ts", ".tsx", ".java")):
            old = flag_names(object_bytes(repo, baseline, path)) if status != "A" else set()
            new = flag_names(object_bytes(repo, candidate, path)) if status != "D" else set()
            new_names.update(new - old)
            removed_names.update(old - new)
    before_ids = [x["id"] for x in before]
    after_ids = [x["id"] for x in after]
    all_grants = sorted(p for p in candidate_paths if p.startswith("deploy/") and p.endswith("-grants.sql"))
    if "20261227144700_AddOrganizationCasePlanConsent" in after_ids and "deploy/organization-case-plan-consent-grants.sql" not in all_grants:
        raise Invalid("organization case-consent migration requires its exact runtime grant file")
    manifest = {
        "format": "charkhoone-acceptance-release-manifest-v1",
        "baseline_sha": baseline,
        "candidate_sha": candidate,
        "baseline_is_ancestor": True,
        "migration_history": {
            "baseline_count": len(before), "candidate_count": len(after),
            "baseline_ids": before_ids, "candidate_ids": after_ids,
            "baseline_history_sha256": history_hash(before_ids),
            "candidate_history_sha256": history_hash(after_ids),
            "append_only_verified": True, "delta": after[len(before):],
        },
        "changed_file_count": len(paths),
        "changed_grants": grant_changes,
        "all_grant_files_inventory_not_apply_list": [
            {"path": p, "sha256": digest(object_bytes(repo, candidate, p))} for p in all_grants
        ],
        "changed_runtime_inputs_review_required": runtime_inputs,
        "release_inputs": [
            {"path": p, "sha256": digest(object_bytes(repo, candidate, p))}
            for p in RELEASE_INPUTS if p in candidate_paths
        ],
        "config_names_observed_in_changed_source_not_complete_or_approved": {
            "added": sorted(new_names), "removed": sorted(removed_names),
        },
        "disabled_capabilities": {
            "worker_creation": "not_authorized",
            "provider_account_registry": "no_runtime_grants_or_production_authority",
            "approved_payment_execution": "no_runtime_grants_or_production_authority_finalizer_provider",
            "real_payment_and_gateway": "not_verified_not_enabled",
            "employee_provider_role_assignment": "separate_verified_issuer_contract_required",
        },
        "mandatory_case_consent_runtime_access": {
            "required": "20261227144700_AddOrganizationCasePlanConsent" in after_ids,
            "reason": "Public plan selection checks the exact active consent even with capture disabled.",
            "grant_file": "deploy/organization-case-plan-consent-grants.sql",
            "allowed": ["SELECT", "INSERT", "UPDATE(WithdrawnAtUtc)"],
        },
        "required_workflows": list(WORKFLOWS),
        "production_access": "none",
        "deployment_authorization": "none",
    }
    return manifest


def verify_history(path: Path, expected: list[str]) -> dict:
    # psql -X -qAt -v ON_ERROR_STOP=1 yields one exact MigrationId per line.
    actual = path.read_text(encoding="utf-8").splitlines()
    if actual != expected:
        raise Invalid(f"applied migration IDs/order differ: actual {len(actual)}, expected {len(expected)}")
    return {"status": "exact_match", "count": len(actual), "sha256": history_hash(actual)}


def read_audit(path: Path, expected: set[str]) -> dict[str, int]:
    rows: dict[str, int] = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        pieces = line.split("\t")
        if len(pieces) != 2 or pieces[0] not in expected or pieces[0] in rows or not re.fullmatch(r"\d+", pieces[1]):
            raise Invalid("missing/duplicate/malformed privilege audit check")
        rows[pieces[0]] = int(pieces[1])
    if rows.keys() != expected:
        raise Invalid("privilege audit check set differs from reviewed contract")
    return rows


def verify_zero_audit(path: Path, expected: set[str]) -> dict:
    rows = read_audit(path, expected)
    bad = sorted(name for name, count in rows.items() if count)
    if bad:
        raise Invalid("privilege audit violations: " + ", ".join(bad))
    return {"status": "all_zero", "checks": len(rows)}


def verify_grant_audit(path: Path, expects_case_consent: bool) -> dict:
    rows = read_audit(path, GRANT_CODES | {"case_consent_present"})
    present = rows.pop("case_consent_present")
    if present != int(expects_case_consent):
        raise Invalid("organization case-consent table presence differs from exact candidate migration history")
    bad = sorted(name for name, count in rows.items() if count)
    if bad:
        raise Invalid("privilege audit violations: " + ", ".join(bad))
    return {"status": "all_zero", "checks": len(rows), "case_consent_present": bool(present)}


def assess_ci(path: Path, candidate: str, branch: str) -> dict:
    if not branch or branch != branch.strip() or len(branch) > 256:
        raise Invalid("CI evidence requires exact branch name")
    runs = json.loads(path.read_text(encoding="utf-8"))
    if isinstance(runs, dict):
        runs = runs.get("workflow_runs")
    if not isinstance(runs, list):
        raise Invalid("CI metadata must contain an array of REST workflow runs")
    # A draft's exact-SHA push or manually dispatched run is development evidence.
    # Main promotion retains the existing all-five exact main push requirement.
    allowed = {"push"} if branch == "main" else {"push", "workflow_dispatch"}
    valid: dict[str, list[dict]] = {name: [] for name in WORKFLOWS}
    for run in runs:
        if not isinstance(run, dict):
            continue
        name = run.get("name")
        if name not in valid or run.get("head_sha") != candidate or run.get("head_branch") != branch or run.get("event") not in allowed:
            continue
        repository = run.get("head_repository") or run.get("repository")
        if not isinstance(repository, dict) or repository.get("full_name") != REPOSITORY:
            continue
        if type(run.get("id")) is not int or run["id"] <= 0:
            continue
        valid[name].append(run)
    result = {}
    for name, matches in valid.items():
        if not matches:
            result[name] = {"status": "missing_exact_run"}
            continue
        newest = max(matches, key=lambda r: r["id"])
        same_id = [r for r in matches if r["id"] == newest["id"]]
        if any((r.get("status"), r.get("conclusion")) != (newest.get("status"), newest.get("conclusion")) for r in same_id):
            raise Invalid("conflicting workflow evidence for the same run")
        ok = newest.get("status") == "completed" and newest.get("conclusion") == "success"
        result[name] = {"id": newest["id"], "event": newest["event"],
                        "status": "success" if ok else "not_successful"}
    return {
        "scope": "main_push" if branch == "main" else "candidate_branch_only",
        "branch": branch, "all_required_success": all(r["status"] == "success" for r in result.values()),
        "runs": result, "live_acceptance_proved": False,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, default=Path("."))
    parser.add_argument("--candidate", required=True, help="exact final checked-in 40-character SHA")
    parser.add_argument("--baseline", default=BASELINE_SHA, help="explicitly reviewed deployed baseline")
    parser.add_argument("--baseline-count", type=int, default=BASELINE_MIGRATIONS)
    parser.add_argument("--phase", choices=("before", "after"), default="before")
    parser.add_argument("--applied-history", type=Path)
    parser.add_argument("--runtime-role-audit", type=Path)
    parser.add_argument("--grant-audit", type=Path, help="post-migration and reviewed grant audit")
    parser.add_argument("--ci-runs", type=Path, help="local GitHub REST workflow runs metadata")
    parser.add_argument("--ci-branch")
    parser.add_argument("--require-ci", action="store_true")
    parser.add_argument("--require-history", action="store_true")
    parser.add_argument("--require-privileges", action="store_true",
                        help="require runtime role audit; after phase also require post-grant audit")
    args = parser.parse_args()
    try:
        if args.baseline_count < 1 or (args.baseline == BASELINE_SHA and args.baseline_count != BASELINE_MIGRATIONS):
            raise Invalid("reviewed live baseline must have exactly 60 migrations")
        if args.grant_audit and args.phase != "after":
            raise Invalid("post-grant audit applies only after migration")
        if bool(args.ci_runs) != bool(args.ci_branch):
            raise Invalid("CI metadata and exact branch must be supplied together")
        manifest = build_source_manifest(args.repo, args.baseline, args.candidate, args.baseline_count)
        expected = manifest["migration_history"]["baseline_ids" if args.phase == "before" else "candidate_ids"]
        history = verify_history(args.applied_history, expected) if args.applied_history else {"status": "not_supplied"}
        runtime = verify_zero_audit(args.runtime_role_audit, RUNTIME_CODES) if args.runtime_role_audit else {"status": "not_supplied"}
        expects_case_consent = "20261227144700_AddOrganizationCasePlanConsent" in manifest["migration_history"]["candidate_ids"]
        grants = verify_grant_audit(args.grant_audit, expects_case_consent) if args.grant_audit else {"status": "not_supplied"}
        ci = assess_ci(args.ci_runs, args.candidate, args.ci_branch) if args.ci_runs else {"status": "not_supplied"}
        manifest["offline_evidence"] = {
            "phase": args.phase, "applied_history": history, "runtime_role": runtime,
            "post_grant_scope": grants, "ci": ci,
            "note": "Caller-supplied local evidence, not independently observed server state or deployment approval.",
        }
        print(json.dumps(manifest, ensure_ascii=False, indent=2, sort_keys=True))
        if args.require_ci and not ci.get("all_required_success"):
            raise Invalid("all five exact-commit workflow runs were not verified")
        if args.require_history and not args.applied_history:
            raise Invalid("exact applied-history file is required")
        if args.require_privileges and (not args.runtime_role_audit or (args.phase == "after" and not args.grant_audit)):
            raise Invalid("required read-only privilege evidence is missing")
    except (Invalid, OSError, UnicodeError, json.JSONDecodeError) as exc:
        print(f"acceptance release manifest blocked: {exc}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
