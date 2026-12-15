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
REVOKE SELECT ON TABLE public.bank_approvals, public.credit_applications, public.credit_eligibility_assessments, public.external_transactions, public.fund_principal_freezes, public.funding_allocations, public.lease_contracts, public.monthly_obligation_components, public.monthly_obligations, public.payment_instructions, public.tenant_contribution_fundings, public.verification_requests, public.audit_events FROM $role;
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

# Separate pilot read readiness from DDL privilege audit.
run_pilot_read_audit() {
  {
    printf 'SET ROLE %s;\n' "$role"
    cat scripts/database/pilot-read-privilege-audit.sql
    printf 'RESET ROLE;\n'
  } | psql_admin > "$1"
}
run_pilot_read_audit "$output_dir/pilot-read-negative.tsv"
test "$(grep -c 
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
pilot_read_privilege_audit=passed
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
^list\t' "$output_dir/pilot-read-negative.tsv")" -eq 12
test "$(grep -c 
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
^detail\t' "$output_dir/pilot-read-negative.tsv")" -eq 1
if grep -q 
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
\tPASS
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
 "$output_dir/pilot-read-negative.tsv"; then
  echo 'ungranted pilot read unexpectedly passed' >&2
  exit 1
fi
psql_admin <<SQL
GRANT SELECT ON TABLE public.bank_approvals, public.credit_applications, public.credit_eligibility_assessments, public.external_transactions, public.fund_principal_freezes, public.funding_allocations, public.lease_contracts, public.monthly_obligation_components, public.monthly_obligations, public.payment_instructions, public.tenant_contribution_fundings, public.verification_requests TO $role;
SQL
run_pilot_read_audit "$output_dir/pilot-list-positive.tsv"
test "$(grep -c 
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
^list\t.*\tPASS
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
 "$output_dir/pilot-list-positive.tsv")" -eq 12
grep -Eq 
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
^detail\taudit_events\tMISSING_SELECT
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
 "$output_dir/pilot-list-positive.tsv"
psql_admin <<SQL
GRANT SELECT ON TABLE public.audit_events TO $role;
SQL
run_pilot_read_audit "$output_dir/pilot-detail-positive.tsv"
test "$(grep -c 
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
\tPASS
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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
 "$output_dir/pilot-detail-positive.tsv")" -eq 13
psql_admin <<SQL
REVOKE SELECT ON TABLE public.bank_approvals, public.credit_applications, public.credit_eligibility_assessments, public.external_transactions, public.fund_principal_freezes, public.funding_allocations, public.lease_contracts, public.monthly_obligation_components, public.monthly_obligations, public.payment_instructions, public.tenant_contribution_fundings, public.verification_requests, public.audit_events FROM $role;
SQL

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
truncate_trigger_negative_audit=rejected
application_object_owner_negative_audit=rejected
staging_production_evidence=not-claimed
EOF

printf 'Runtime role ownership and DDL bypass audit semantics passed.\n'
