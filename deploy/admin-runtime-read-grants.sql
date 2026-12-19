-- Run with the Charkhoone database owner, in the Charkhoone database only.
-- Required: psql -v ON_ERROR_STOP=1 -1 -v app_role=<actual API runtime role> -f this-file
-- These are read paths; do not grant writes, ownership, or broad schema access.
GRANT SELECT ON TABLE
    normal_settlements,
    cancellation_settlements,
    lease_contracts,
    lease_contract_terms,
    audit_events,
    bank_loan_plan_versions,
    funding_allocations,
    tenant_contribution_fundings,
    tenant_contributions,
    external_transactions,
    journal_entries,
    journal_lines,
    contract_delinquencies,
    coverage_payments,
    monthly_obligations,
    tenant_contribution_replenishments,
    lost_fund_returns,
    verification_requests,
    lease_contract_schedule_months,
    frozen_principals,
    fund_principal_freezes
TO :"app_role";

-- Report effective read permissions for the exact runtime role.
SELECT table_name,
       has_table_privilege(:'app_role', table_name, 'SELECT') AS can_read
FROM unnest(ARRAY[
    'normal_settlements', 'cancellation_settlements',
    'lease_contracts', 'lease_contract_terms', 'audit_events',
    'bank_loan_plan_versions', 'funding_allocations', 'tenant_contribution_fundings',
    'tenant_contributions', 'external_transactions', 'journal_entries', 'journal_lines',
    'contract_delinquencies', 'coverage_payments', 'monthly_obligations',
    'tenant_contribution_replenishments', 'lost_fund_returns', 'verification_requests', 'lease_contract_schedule_months', 'frozen_principals', 'fund_principal_freezes'
]) AS required(table_name);
