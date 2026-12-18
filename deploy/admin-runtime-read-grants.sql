-- Run with the Charkhoone database owner, in the Charkhoone database only.
-- Required: psql -v ON_ERROR_STOP=1 -1 -v app_role=<actual API runtime role> -f this-file
-- These are read paths; do not grant writes, ownership, or broad schema access.
GRANT SELECT ON TABLE
    normal_settlements,
    cancellation_settlements,
    lease_contracts,
    lease_contract_terms,
    audit_events,
    bank_loan_plan_versions
TO :"app_role";

-- Fail if the exact runtime role cannot read one of the required tables.
SELECT table_name,
       has_table_privilege(:'app_role', table_name, 'SELECT') AS can_read
FROM unnest(ARRAY[
    'normal_settlements', 'cancellation_settlements',
    'lease_contracts', 'lease_contract_terms', 'audit_events',
    'bank_loan_plan_versions'
]) AS required(table_name);
