#!/usr/bin/env bash
set -euo pipefail

[[ ${GITHUB_ACTIONS:-} == true && ${CI:-} == true ]] || { echo 'CI-only runtime role audit semantics'; exit 1; }
: "${POSTGRES_CONTAINER_ID:?PostgreSQL service container required}"

role=charkhoone_runtime_audit_ci
database=charkhoone_integration
output_dir=artifacts/database/runtime-evidence/runtime-role-semantics
mkdir -p "$output_dir"

psql_admin() {
  docker exec -i "$POSTGRES_CONTAINER_ID" psql -X -q -A -t -F $'\t' \
    -v ON_ERROR_STOP=1 -U postgres -d "$database" "$@"
}

psql_admin <<SQL
DROP ROLE IF EXISTS $role;
CREATE ROLE $role NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
SQL

cleanup() {
  psql_admin >/dev/null 2>&1 <<SQL || true
RESET ROLE;
REVOKE TRUNCATE, TRIGGER ON TABLE public.journal_entries FROM $role;
DROP TABLE IF EXISTS public.runtime_role_owner_fixture;
DROP FUNCTION IF EXISTS public.charkhoone_runtime_role_owner_fixture();
DROP OWNED BY $role;
DROP ROLE IF EXISTS $role;
SQL
}
trap cleanup EXIT

run_audit() {
  local output=$1
  {
    printf 'SET ROLE %s;\n' "$role"
    cat scripts/database/runtime-role-audit.sql
    printf 'RESET ROLE;\n'
  } | psql_admin > "$output"
  test -s "$output"
}

positive="$output_dir/restricted-role.tsv"
run_audit "$positive"
python3 scripts/database/verify-runtime-role.py "$positive"

# Apply the exact financial admin grants to a disposable role on CI PostgreSQL.
psql_admin -1 -f - -v "app_role=$role" < deploy/admin-financial-settings-grants.sql > "$output_dir/financial-grants.tsv"
test -s "$output_dir/financial-grants.tsv"
if grep -q $'\tf$' "$output_dir/financial-grants.tsv"; then
  echo 'Missing financial admin privilege' >&2
  exit 1
fi

psql_admin > "$output_dir/immutable-financial-grants.tsv" <<SQL
SELECT tbl, privilege, has_table_privilege('$role', tbl, privilege)
FROM unnest(ARRAY['partner_revenue_agreements','membership_purchase_snapshots','membership_usages']) AS t(tbl)
CROSS JOIN unnest(ARRAY['UPDATE','DELETE','TRUNCATE','TRIGGER','REFERENCES']) AS p(privilege);
SQL
test "$(wc -l < "$output_dir/immutable-financial-grants.tsv")" -eq 15
if grep -q $'\tt$' "$output_dir/immutable-financial-grants.tsv"; then
  echo 'Immutable finance data received a forbidden runtime privilege' >&2
  exit 1
fi
psql_admin -1 -f - -v "app_role=$role" < deploy/admin-partner-delete-grants.sql > "$output_dir/partner-delete-grants.tsv"
grep -qx 't' "$output_dir/partner-delete-grants.tsv"
psql_admin > "$output_dir/partner-delete-negative.tsv" <<SQL
SELECT tbl, has_table_privilege('$role',tbl,'DELETE')
FROM unnest(ARRAY['central_bank_directory','central_organization_directory','brokerage_partners','partner_revenue_agreements']) AS t(tbl);
SQL
test "$(wc -l < "$output_dir/partner-delete-negative.tsv")" -eq 4
if grep -q 
python3 scripts/database/verify-runtime-role.py "$output_dir/financial-grants-role-audit.tsv"

psql_admin <<SQL
GRANT TRUNCATE, TRIGGER ON TABLE public.journal_entries TO $role;
SQL

privileged="$output_dir/ddl-privilege-negative.tsv"
run_audit "$privileged"
grep -Eq $'^application_table_truncate_privilege\t[1-9][0-9]*$' "$privileged"
grep -Eq $'^application_table_trigger_privilege\t[1-9][0-9]*$' "$privileged"
if python3 scripts/database/verify-runtime-role.py "$privileged" >/dev/null 2>&1; then
  echo 'runtime role verifier unexpectedly accepted TRUNCATE/TRIGGER privileges' >&2
  exit 1
fi

psql_admin <<SQL
REVOKE TRUNCATE, TRIGGER ON TABLE public.journal_entries FROM $role;
CREATE TABLE public.runtime_role_owner_fixture (id integer);
ALTER TABLE public.runtime_role_owner_fixture OWNER TO $role;
CREATE FUNCTION public.charkhoone_runtime_role_owner_fixture()
RETURNS integer
LANGUAGE sql
AS 'SELECT 1';
ALTER FUNCTION public.charkhoone_runtime_role_owner_fixture() OWNER TO $role;
SQL

owner="$output_dir/ownership-negative.tsv"
run_audit "$owner"
grep -Eq $'^application_table_owner\t[1-9][0-9]*$' "$owner"
grep -Eq $'^application_function_owner\t[1-9][0-9]*$' "$owner"
if python3 scripts/database/verify-runtime-role.py "$owner" >/dev/null 2>&1; then
  echo 'runtime role verifier unexpectedly accepted application object ownership' >&2
  exit 1
fi

cat > "$output_dir/scope.txt" <<'EOF'
scope=disposable-ci-postgres
restricted_role_positive_audit=passed
financial_admin_grant_check=passed
immutable_financial_tables_negative_privileges=passed
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
\tt
python3 scripts/database/verify-runtime-role.py "$output_dir/financial-grants-role-audit.tsv"

psql_admin <<SQL
GRANT TRUNCATE, TRIGGER ON TABLE public.journal_entries TO $role;
SQL

privileged="$output_dir/ddl-privilege-negative.tsv"
run_audit "$privileged"
grep -Eq $'^application_table_truncate_privilege\t[1-9][0-9]*$' "$privileged"
grep -Eq $'^application_table_trigger_privilege\t[1-9][0-9]*$' "$privileged"
if python3 scripts/database/verify-runtime-role.py "$privileged" >/dev/null 2>&1; then
  echo 'runtime role verifier unexpectedly accepted TRUNCATE/TRIGGER privileges' >&2
  exit 1
fi

psql_admin <<SQL
REVOKE TRUNCATE, TRIGGER ON TABLE public.journal_entries FROM $role;
CREATE TABLE public.runtime_role_owner_fixture (id integer);
ALTER TABLE public.runtime_role_owner_fixture OWNER TO $role;
CREATE FUNCTION public.charkhoone_runtime_role_owner_fixture()
RETURNS integer
LANGUAGE sql
AS 'SELECT 1';
ALTER FUNCTION public.charkhoone_runtime_role_owner_fixture() OWNER TO $role;
SQL

owner="$output_dir/ownership-negative.tsv"
run_audit "$owner"
grep -Eq $'^application_table_owner\t[1-9][0-9]*$' "$owner"
grep -Eq $'^application_function_owner\t[1-9][0-9]*$' "$owner"
if python3 scripts/database/verify-runtime-role.py "$owner" >/dev/null 2>&1; then
  echo 'runtime role verifier unexpectedly accepted application object ownership' >&2
  exit 1
fi

cat > "$output_dir/scope.txt" <<'EOF'
scope=disposable-ci-postgres
restricted_role_positive_audit=passed
financial_admin_grant_check=passed
immutable_financial_tables_negative_privileges=passed
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
 "$output_dir/partner-delete-negative.tsv"; then
  echo 'Partner deletion granted an unguarded DELETE privilege' >&2
  exit 1
fi
run_audit "$output_dir/financial-grants-role-audit.tsv"
python3 scripts/database/verify-runtime-role.py "$output_dir/financial-grants-role-audit.tsv"

psql_admin <<SQL
GRANT TRUNCATE, TRIGGER ON TABLE public.journal_entries TO $role;
SQL

privileged="$output_dir/ddl-privilege-negative.tsv"
run_audit "$privileged"
grep -Eq $'^application_table_truncate_privilege\t[1-9][0-9]*$' "$privileged"
grep -Eq $'^application_table_trigger_privilege\t[1-9][0-9]*$' "$privileged"
if python3 scripts/database/verify-runtime-role.py "$privileged" >/dev/null 2>&1; then
  echo 'runtime role verifier unexpectedly accepted TRUNCATE/TRIGGER privileges' >&2
  exit 1
fi

psql_admin <<SQL
REVOKE TRUNCATE, TRIGGER ON TABLE public.journal_entries FROM $role;
CREATE TABLE public.runtime_role_owner_fixture (id integer);
ALTER TABLE public.runtime_role_owner_fixture OWNER TO $role;
CREATE FUNCTION public.charkhoone_runtime_role_owner_fixture()
RETURNS integer
LANGUAGE sql
AS 'SELECT 1';
ALTER FUNCTION public.charkhoone_runtime_role_owner_fixture() OWNER TO $role;
SQL

owner="$output_dir/ownership-negative.tsv"
run_audit "$owner"
grep -Eq $'^application_table_owner\t[1-9][0-9]*$' "$owner"
grep -Eq $'^application_function_owner\t[1-9][0-9]*$' "$owner"
if python3 scripts/database/verify-runtime-role.py "$owner" >/dev/null 2>&1; then
  echo 'runtime role verifier unexpectedly accepted application object ownership' >&2
  exit 1
fi

cat > "$output_dir/scope.txt" <<'EOF'
scope=disposable-ci-postgres
restricted_role_positive_audit=passed
financial_admin_grant_check=passed
immutable_financial_tables_negative_privileges=passed
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
