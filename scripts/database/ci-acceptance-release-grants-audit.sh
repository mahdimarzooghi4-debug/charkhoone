#!/usr/bin/env bash
set -euo pipefail

[[ ${GITHUB_ACTIONS:-} == true && ${CI:-} == true ]] || { echo 'disposable CI-only acceptance grants audit'; exit 1; }
: "${POSTGRES_CONTAINER_ID:?PostgreSQL CI service container required}"
database=charkhoone_integration
role=charkhoone_acceptance_grants_ci
out=artifacts/database/runtime-evidence/acceptance-release-grants
mkdir -p "$out"

psql_admin() {
    docker exec -i "$POSTGRES_CONTAINER_ID" psql -X -q -A -t -F $'\t' \
       -v ON_ERROR_STOP=1 -U postgres -d "$database" "$@"
}
[[ "$(psql_admin -c 'SELECT current_database()')" == "$database" ]]
[[ "$(psql_admin -c "SELECT count(*) FROM pg_roles WHERE rolname='$role'")" == 0 ]]
psql_admin -c "CREATE ROLE $role NOLOGIN NOSUPERUSER NOCREATEROLE NOCREATEDB NOREPLICATION NOBYPASSRLS"
cleanup() {
    psql_admin >/dev/null 2>&1 <<SQL || true
RESET ROLE;
DROP OWNED BY $role;
DROP ROLE IF EXISTS $role;
SQL
}
trap cleanup EXIT

# Apply only the exact changed acceptance grant files to this disposable role.
for path in \
    deploy/bank-plan-authoring-grants.sql \
    deploy/brokerage-initial-activation-grants.sql \
    deploy/brokerage-monthly-profit-reporting-grants.sql \
    deploy/brokerage-profit-employee-capabilities-grants.sql \
    deploy/shared-confirmed-payment-read-grants.sql \
    deploy/structured-monthly-collection-grants.sql \
    deploy/structured-monthly-payout-grants.sql \
    deploy/bound-initial-contribution-grants.sql \
    deploy/bank-funding-payment-request-grants.sql \
    deploy/brokerage-employee-capabilities-grants.sql \
    deploy/scoped-partner-employee-role-issuance-grants.sql \
    deploy/scoped-partner-employee-plan-grants.sql \
    deploy/organization-beneficiary-roster-grants.sql \
    deploy/organization-panel-read-grants.sql; do
    psql_admin -1 -v "app_role=$role" -f - < "$path" >/dev/null
done
case_expected=0
if [[ -f deploy/organization-case-plan-consent-grants.sql ]]; then
    psql_admin -1 -v "app_role=$role" -f - < deploy/organization-case-plan-consent-grants.sql >/dev/null
    case_expected=1
fi
audit() {
    { printf 'SET ROLE %s;\n' "$role"; cat scripts/database/acceptance-release-grants-audit.sql; printf 'RESET ROLE;\n'; } |
        psql_admin > "$1"
}
verify() {
    python3 - "$1" "$case_expected" <<'PY'
import pathlib, runpy, sys
module = runpy.run_path("scripts/release/acceptance-release-manifest.py", run_name="acceptance_manifest_test")
module["verify_grant_audit"](pathlib.Path(sys.argv[1]), sys.argv[2] == "1")
PY
}

audit "$out/restricted.tsv"
verify "$out/restricted.tsv"
{ printf 'SET ROLE %s;\n' "$role"; cat scripts/database/runtime-role-audit.sql; printf 'RESET ROLE;\n'; } |
    psql_admin > "$out/runtime-role.tsv"
python3 scripts/database/verify-runtime-role.py "$out/runtime-role.tsv"

# Prove the post-grant audit would detect a narrowly accidental forbidden new
# payment read, and a forbidden identity overwrite permission. Fixture only.
psql_admin -c "GRANT SELECT ON public.approved_payment_execution_claims TO $role"
audit "$out/payment-negative.tsv"
grep -Eq $'^disabled_payment_tables_access\t[1-9][0-9]*$' "$out/payment-negative.tsv"
if verify "$out/payment-negative.tsv" >/dev/null 2>&1; then
    echo 'Disabled payment-role privilege unexpectedly accepted' >&2; exit 1
fi
psql_admin -c "REVOKE SELECT ON public.approved_payment_execution_claims FROM $role"

psql_admin -c "GRANT UPDATE (\"NationalDigest\") ON public.organization_beneficiary_roster TO $role"
audit "$out/identity-negative.tsv"
grep -Eq $'^acceptance_forbidden_column_privileges\t[1-9][0-9]*$' "$out/identity-negative.tsv"
if verify "$out/identity-negative.tsv" >/dev/null 2>&1; then
    echo 'Immutable identity overwrite privilege unexpectedly accepted' >&2; exit 1
fi
psql_admin -c "REVOKE UPDATE (\"NationalDigest\") ON public.organization_beneficiary_roster FROM $role"
if [[ "$case_expected" == 1 ]]; then
    psql_admin -c "GRANT UPDATE (\"ApplicationId\") ON public.organization_case_plan_consents TO $role"
    audit "$out/case-consent-negative.tsv"
    grep -Eq $'^acceptance_forbidden_column_privileges\t[1-9][0-9]*$' "$out/case-consent-negative.tsv"
    if verify "$out/case-consent-negative.tsv" >/dev/null 2>&1; then
        echo 'Case consent immutable application binding privilege unexpectedly accepted' >&2; exit 1
    fi
    psql_admin -c "REVOKE UPDATE (\"ApplicationId\") ON public.organization_case_plan_consents FROM $role"
fi
audit "$out/after-fixtures.tsv"
verify "$out/after-fixtures.tsv"
printf 'Acceptance grant positive and negative semantics passed on disposable CI PostgreSQL only.\n'
