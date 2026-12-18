#!/usr/bin/env python3
"""Private local backup only. No migration, image load, restart, or restore."""
import hashlib
import json
import os
from pathlib import Path
import re
import resource
import shutil
import stat
import subprocess
import sys

ROOT = Path("/opt/charkhoone")
RELEASE = "9e4e4226be5b66deaaa481bedd455176f2f5a41e"
BASE = "75946e2fd862594fe4189d769ed183d2a3ff8693"
CONFIG = {
    "deploy/compose.release.yaml": "30e3ba3e836fdc453b575215d2de08faba41ef6559fb77aed9e86fa912dbb3df",
    "deploy/keycloak/compose.identity.yaml": "8cc19ff59b327dfec20a4d68a1bf73ce3b97ad344ffd4cd988b66e86c9faa4b6",
    "deploy/nginx/charkhoone.conf": "cb95ad8d83fd1ce01dc4c65439ed576dcd36d37bdeaa3c25791772b065543dff",
}
IMAGES = {
    "api": "sha256:1fdd35255823c9c437dde593124151138a86474800e8e9a86ffa37df4c934659",
    "web": "sha256:503ff3e5c5921a8e12d46e5659aa3acb1b1af40b948fbd4052f44c4727e9041e",
    "admin-auth": "sha256:c3415e8660af553f5e18f5d90db050614c02493c0ac6260ac59442f6d9b12048",
    "session-redis": "sha256:7c001f908c1ff6b7cb87fabf75dce17abea4de0f4a4a1e26d94a43a7c2a4ddb2",
    "nginx": "sha256:5616878291a2eed594aee8db4dade5878cf7edcb475e59193904b198d9b830de",
}


class Blocked(Exception):
    pass


def require(condition, code):
    if not condition:
        raise Blocked(code)


def run(args, *, timeout=30, stdin=None):
    return subprocess.run(args, stdin=stdin if stdin is not None else subprocess.DEVNULL,
                          stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          check=True, timeout=timeout).stdout


def sha(path):
    with path.open("rb") as f:
        h = hashlib.sha256()
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
        return h.hexdigest()


def regular(path):
    require(path.is_file() and not path.is_symlink() and path.resolve() == path,
            "UNEXPECTED_FILE_PATH")


def env_map(obj):
    out = {}
    for pair in obj["Config"]["Env"]:
        key, val = pair.split("=", 1)
        require(key not in out, "DUPLICATE_RUNTIME_ENV")
        out[key] = val
    return out


def parse_connection(value):
    # Reject complex or quoted strings rather than guessing their meaning.
    require(bool(value) and not any(c in value for c in "\"'\r\n"), "CONNECTION_FORMAT_REVIEW_REQUIRED")
    fields = {}
    allowed = {"host", "port", "database", "username", "password", "ssl mode",
               "pooling", "timeout", "command timeout", "application name",
               "minimum pool size", "maximum pool size"}
    for part in value.split(";"):
        if not part.strip():
            continue
        key, sep, val = part.partition("=")
        key = key.strip().lower()
        require(sep and key in allowed and key not in fields, "CONNECTION_FORMAT_REVIEW_REQUIRED")
        fields[key] = val.strip()
    require(fields.get("host") == "charkhoone-postgres" and fields.get("port", "5432") == "5432",
            "UNEXPECTED_DATABASE_ENDPOINT")
    for key in ("database", "username"):
        require(bool(re.fullmatch(r"[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,62}", fields.get(key, ""))),
                "UNEXPECTED_DATABASE_IDENTITY")
    require(fields["database"] not in {"postgres", "template0", "template1"}, "UNEXPECTED_DATABASE_IDENTITY")
    return fields["database"], fields["username"]


def inspect(container):
    require(bool(re.fullmatch(r"[a-zA-Z0-9_.-]+", container)), "INVALID_CONTAINER")
    return json.loads(run(["docker", "inspect", "--type", "container", container]))[0]


def verify_runtime():
    require(ROOT.resolve() == ROOT, "UNEXPECTED_PROJECT_PATH")
    os.chdir(ROOT)
    require(run(["git", "rev-parse", "HEAD"]).decode().strip() == BASE, "CHECKOUT_CHANGED")
    origin = run(["git", "config", "--get", "remote.origin.url"]).decode().strip()
    require(origin in {"https://github.com/mahdimarzooghi4-debug/charkhoone.git",
                       "https://github.com/mahdimarzooghi4-debug/charkhoone",
                       "git@github.com:mahdimarzooghi4-debug/charkhoone.git"}, "REPOSITORY_MISMATCH")
    require(run(["git", "diff", "--cached", "--name-only"]) == b"", "STAGED_CHANGES")
    require(set(run(["git", "diff", "--name-only"]).decode().splitlines()) == set(CONFIG), "TRACKED_PATHS_CHANGED")
    for rel, digest in CONFIG.items():
        p = ROOT / rel
        regular(p)
        require(sha(p) == digest, "RUNTIME_CONFIG_CHANGED")
    env = ROOT / "runtime/release.env"
    regular(env)
    compose = ["docker", "compose", "-p", "charkhoone-release", "--env-file", str(env),
               "-f", str(ROOT / "deploy/compose.release.yaml")]
    run(compose + ["config", "--quiet"])
    objects = {}
    for service, image in IMAGES.items():
        ids = run(compose + ["ps", "-q", service]).decode().splitlines()
        require(len(ids) == 1, "EXPECTED_SERVICE_NOT_RUNNING")
        obj = inspect(ids[0])
        labels = obj["Config"]["Labels"]
        require(labels.get("com.docker.compose.project") == "charkhoone-release" and
                labels.get("com.docker.compose.service") == service and obj["State"]["Running"] and
                obj["Image"] == image, "RUNTIME_BASELINE_CHANGED")
        objects[service] = obj
    require(not run(compose + ["ps", "-q", "worker"]).strip(), "WORKER_STATE_CHANGED")
    return objects


def db_call(db, admin, database, args):
    # Password stays inside existing DB container. No credentials in logs.
    return ["docker", "exec", db, "sh", "-c",
        'set -eu; export PGPASSWORD="${POSTGRES_PASSWORD:-}"; exec "$@"',
        "sh", *args, "-U", admin, "-d", database]


def main():
    require(len(sys.argv) == 3 and all(re.fullmatch(r"[0-9]+", v) for v in sys.argv[1:]), "BAD_RUN_ID")
    os.umask(0o077)
    objects = verify_runtime()
    api = objects["api"]
    database, runtime_user = parse_connection(env_map(api).get("ConnectionStrings__Postgres", ""))
    db = inspect("charkhoone-postgres")
    require(db["Name"] == "/charkhoone-postgres" and db["State"]["Running"], "DB_CONTAINER_MISMATCH")
    network = "charkhoone_private"
    a_net = api["NetworkSettings"]["Networks"].get(network, {})
    d_net = db["NetworkSettings"]["Networks"].get(network, {})
    require(bool(a_net.get("NetworkID")) and a_net["NetworkID"] == d_net.get("NetworkID"), "DB_NETWORK_MISMATCH")
    db_env = env_map(db)
    admin = db_env.get("POSTGRES_USER", "")
    require(bool(re.fullmatch(r"[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,62}", admin)) and
            admin != runtime_user and db_env.get("POSTGRES_DB") == database,
            "BACKUP_IDENTITY_REVIEW_REQUIRED")
    dbid = db["Id"]
    def query(sql):
        return run(db_call(dbid, admin, database, ["psql", "-X", "-qAt", "-F", "|",
                   "-v", "ON_ERROR_STOP=1", "-c", sql])).decode().strip()
    identity = query("SELECT current_database(), current_user, pg_is_in_recovery(), pg_database_size(current_database())").split("|")
    require(len(identity) == 4 and identity[:3] == [database, admin, "f"] and identity[3].isdigit(),
            "DATABASE_IDENTITY_MISMATCH")
    history = query('SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId"').splitlines()
    require(bool(history) and all(re.fullmatch(r"[0-9]{14}_[a-zA-Z0-9_]+", v) for v in history),
            "MIGRATION_HISTORY_UNRECOGNIZED")
    free = shutil.disk_usage(ROOT).free
    db_bytes = int(identity[3])
    require(db_bytes > 0 and free > 2 * db_bytes, "INSUFFICIENT_BACKUP_HEADROOM")
    parent = ROOT / "runtime" / "release-backups"
    require(parent.parent.resolve() == parent.parent and parent.parent.is_dir(), "BACKUP_PARENT_UNSAFE")
    parent.mkdir(mode=0o700, exist_ok=True)
    require(parent.resolve() == parent and parent.is_dir() and
            parent.stat().st_uid == os.geteuid() and stat.S_IMODE(parent.stat().st_mode) == 0o700,
            "BACKUP_PARENT_UNSAFE")
    out = parent / ("release-" + RELEASE + "-" + "-".join(sys.argv[1:]))
    out.mkdir(mode=0o700)
    for rel in (*CONFIG, "runtime/release.env"):
        src = ROOT / rel
        regular(src)
        dest = out / rel.replace("/", "__")
        with src.open("rb") as f, dest.open("xb") as g:
            shutil.copyfileobj(f, g)
        require(sha(src) == sha(dest), "CONFIG_BACKUP_MISMATCH")
    (out / "migration-history.txt").write_text("\n".join(history) + "\n")
    (out / "image-ids.json").write_text(json.dumps({s: o["Image"] for s, o in objects.items()}, sort_keys=True) + "\n")
    dump = out / "application.dump"
    def limit_file():
        resource.setrlimit(resource.RLIMIT_FSIZE, (free // 2, free // 2))
    with dump.open("xb") as dest:
        subprocess.run(db_call(dbid, admin, database, ["pg_dump", "--format=custom", "--no-password",
                       "--lock-wait-timeout=5s"]), stdin=subprocess.DEVNULL,
                       stdout=dest, stderr=subprocess.DEVNULL, check=True, timeout=480, preexec_fn=limit_file)
        dest.flush()
        os.fsync(dest.fileno())
    require(dump.stat().st_size > 0, "BACKUP_EMPTY")
    with dump.open("rb") as src:
        catalog = run(["docker", "exec", "-i", dbid, "pg_restore", "--list"], stdin=src, timeout=90)
    require(bool(catalog.strip()) and b"TABLE" in catalog, "BACKUP_CATALOG_INVALID")
    verify_runtime()
    require(query('SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId"').splitlines() == history,
            "SCHEMA_CHANGED_DURING_BACKUP")
    manifest = {p.name: sha(p) for p in sorted(out.iterdir()) if p.is_file()}
    with (out / "SHA256SUMS.json").open("x") as f:
        json.dump(manifest, f, sort_keys=True)
        f.write("\n")
        f.flush()
        os.fsync(f.fileno())
    require(all(sha(out / name) == digest for name, digest in manifest.items()), "CHECKSUM_MISMATCH")
    (out / "BACKUP_COMPLETE").write_text("local_dump_and_catalog_verified=true\nisolated_restore_verified=false\n")
    print("CHARKHOONE_LOCAL_BACKUP_AND_CATALOG_VERIFIED")
    print("migration_history_count=" + str(len(history)))
    print("backup_bytes=" + str(dump.stat().st_size))
    print("ISOLATED_RESTORE_AND_OFFHOST_BACKUP_STILL_REQUIRED")
    print("DEPLOYMENT_ACTION_NONE")


def self_test():
    assert parse_connection("Host=charkhoone-postgres;Database=charkhoone;Username=runtime;Password=secret") == ("charkhoone", "runtime")
    for val in ("Host=moon-db;Database=moon;Username=root",
                "Host=charkhoone-postgres;Host=moon-db;Database=x;Username=y",
                "Host=charkhoone-postgres;Database=postgres;Username=x",
                "Host=charkhoone-postgres;Database=x;User ID=y",
                'Host=charkhoone-postgres;Database=x;Username=y;Password="a;b"'):
        try:
            parse_connection(val)
        except Blocked:
            continue
        raise AssertionError("Unexpected admission")
    print("backup_connection_parser_self_test=passed")


if __name__ == "__main__":
    try:
        if sys.argv[1:] == ["--self-test"]:
            self_test()
        else:
            main()
    except Blocked as exc:
        print(str(exc), file=sys.stderr)
        sys.exit(1)
    except (OSError, ValueError, KeyError, TypeError, IndexError, subprocess.SubprocessError):
        print("BACKUP_PREFLIGHT_OR_EXECUTION_FAILED_NO_SECRET_OUTPUT", file=sys.stderr)
        sys.exit(1)
