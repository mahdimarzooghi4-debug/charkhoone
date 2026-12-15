-- Read-only pilot read readiness; execute as actual application runtime role.
WITH requirements(scope, relation_name) AS (
    VALUES
        ('list', 'bank_approvals'),
        ('list', 'credit_applications'),
        ('list', 'credit_eligibility_assessments'),
        ('list', 'external_transactions'),
        ('list', 'fund_principal_freezes'),
        ('list', 'funding_allocations'),
        ('list', 'lease_contracts'),
        ('list', 'monthly_obligation_components'),
        ('list', 'monthly_obligations'),
        ('list', 'payment_instructions'),
        ('list', 'tenant_contribution_fundings'),
        ('list', 'verification_requests'),
        ('detail', 'audit_events')
), resolved AS (
    SELECT scope, relation_name,
           to_regclass(format('public.%I', relation_name)) AS relation_oid
    FROM requirements
)
SELECT scope, relation_name,
       CASE
           WHEN relation_oid IS NULL THEN 'MISSING_TABLE'
           WHEN NOT has_schema_privilege(current_user, 'public', 'USAGE') THEN 'MISSING_SCHEMA_USAGE'
           WHEN NOT has_table_privilege(current_user, relation_oid, 'SELECT') THEN 'MISSING_SELECT'
           ELSE 'PASS'
       END AS result
FROM resolved
ORDER BY scope, relation_name;
