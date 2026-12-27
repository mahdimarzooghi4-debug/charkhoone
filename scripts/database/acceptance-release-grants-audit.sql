-- Read-only post-migration and post-reviewed-grant acceptance checks.
-- Connect as the EXACT Charkhoone application runtime role (not the owner,
-- migration, worker, Moon or identity role). Output: check_code<TAB>violations, except case_consent_present (0/1 marker).
-- Never apply GRANT/REVOKE or modify schemas from this audit.
BEGIN READ ONLY;

WITH
case_consent(table_name) AS (
    SELECT 'organization_case_plan_consents'::text
    WHERE to_regclass('public.organization_case_plan_consents') IS NOT NULL
),
required_table(table_name, privilege_name) AS (
    VALUES
      ('brokerage_initial_activations','SELECT'),
      ('bank_loan_plan_organizations','SELECT'),
      ('central_organization_beneficiary_grants','SELECT'),
      ('central_organization_beneficiary_grants','INSERT'),
      ('organization_beneficiary_roster_key','SELECT'),
      ('organization_beneficiary_roster_key','INSERT'),
      ('organization_beneficiary_roster','SELECT'),
      ('organization_beneficiary_roster','INSERT'),
      ('organization_beneficiary_account_consents','SELECT'),
      ('organization_beneficiary_account_consents','INSERT'),
      ('central_bank_brokerage_relationships','SELECT'),
      ('central_bank_brokerage_relationships','INSERT'),
      ('bank_loan_plan_brokerage_bindings','SELECT'),
      ('bank_loan_plan_brokerage_bindings','INSERT'),
      ('credit_application_brokerage_bindings','SELECT'),
      ('credit_application_brokerage_bindings','INSERT'),
      ('brokerage_employee_agreement_grants','SELECT'),
      ('brokerage_employee_agreement_grants','INSERT'),
      ('brokerage_employee_profit_grants','SELECT'),('brokerage_employee_profit_grants','INSERT'),
      ('brokerage_employee_role_issuances','SELECT'),
      ('brokerage_employee_role_issuances','INSERT'),
      ('scoped_partner_employee_role_issuances','SELECT'),
      ('scoped_partner_employee_role_issuances','INSERT'),
      ('scoped_partner_employee_plan_grants','SELECT'),
      ('scoped_partner_employee_plan_grants','INSERT'),
      ('brokerage_confirmed_resource_movements','SELECT'),('brokerage_confirmed_profit_receipts','SELECT'),
      ('shared_confirmed_admin_payments','SELECT'),('shared_confirmed_bank_payments','SELECT'),('shared_confirmed_organization_payments','SELECT'),
      ('structured_collection_fenced_contracts','SELECT'),('structured_monthly_collection_read','SELECT'),
      ('structured_monthly_collection_requests','SELECT'),('structured_monthly_collection_requests','INSERT'),
      ('structured_monthly_payout_read','SELECT'),('structured_monthly_payout_requests','SELECT'),('structured_monthly_payout_requests','INSERT'),
      ('bound_initial_contribution_cases','SELECT'),('bound_membership_confirmed_receipts','SELECT'),('bound_initial_contribution_membership','SELECT'),('bound_initial_contribution_receipts','SELECT'),('bound_initial_contribution_fence','SELECT'),('bound_initial_contribution_claim_keys','SELECT'),
      ('bound_initial_contribution_requests','SELECT'),('bound_initial_contribution_requests','INSERT'),
      ('bank_funding_payment_requests','SELECT'),('bank_funding_payment_requests','INSERT'),
      ('bank_funding_legacy_overlap_evidence','SELECT'),('bank_funding_payment_claim_keys','SELECT'),('bank_funding_any_approved_instruction_keys','SELECT'),
      ('brokerage_monthly_profit_reports','SELECT'),('brokerage_monthly_profit_reports','INSERT'),
      ('brokerage_monthly_profit_payment_requests','SELECT'),('brokerage_monthly_profit_payment_requests','INSERT')
    UNION ALL SELECT table_name,'SELECT' FROM case_consent
    UNION ALL SELECT table_name,'INSERT' FROM case_consent
),
required_column(table_name, column_name, privilege_name) AS (
    VALUES
      ('brokerage_initial_activations','BrokerageId','INSERT'),
      ('brokerage_initial_activations','UserId','INSERT'),
      ('brokerage_initial_activations','Subject','INSERT'),
      ('brokerage_initial_activations','AuthorizedBy','INSERT'),
      ('brokerage_initial_activations','AuthorizedAtUtc','INSERT'),
      ('brokerage_initial_activations','State','INSERT'),
      ('brokerage_initial_activations','State','UPDATE'),
      ('brokerage_initial_activations','ResolvedAtUtc','UPDATE'),
      ('central_organization_beneficiary_grants','RevokedBy','UPDATE'),
      ('central_organization_beneficiary_grants','RevokedAtUtc','UPDATE'),
      ('organization_beneficiary_roster','RevokedBy','UPDATE'),
      ('organization_beneficiary_roster','RevokedAtUtc','UPDATE'),
      ('organization_beneficiary_roster','FirstName','UPDATE'),
      ('organization_beneficiary_roster','LastName','UPDATE'),
      ('organization_beneficiary_roster','MobileDigest','UPDATE'),
      ('organization_beneficiary_roster','MobileLastFour','UPDATE'),
      ('organization_beneficiary_account_consents','RevokedAtUtc','UPDATE'),
      ('central_bank_brokerage_relationships','RevokedBy','UPDATE'),
      ('central_bank_brokerage_relationships','RevokedAtUtc','UPDATE'),
      ('central_bank_plan_drafts','BrokerageRelationshipId','UPDATE'),
      ('brokerage_employee_agreement_grants','RevokedBy','UPDATE'),
      ('brokerage_employee_agreement_grants','RevokedAtUtc','UPDATE'),
      ('brokerage_employee_profit_grants','RevokedBy','UPDATE'),('brokerage_employee_profit_grants','RevokedAtUtc','UPDATE'),
      ('brokerage_employee_role_issuances','State','UPDATE'),
      ('brokerage_employee_role_issuances','UpdatedAtUtc','UPDATE'),
      ('scoped_partner_employee_role_issuances','State','UPDATE'),
      ('scoped_partner_employee_role_issuances','UpdatedAtUtc','UPDATE'),
      ('scoped_partner_employee_plan_grants','RevokedBy','UPDATE'),
      ('scoped_partner_employee_plan_grants','RevokedAtUtc','UPDATE')
    UNION ALL SELECT table_name,'WithdrawnAtUtc','UPDATE' FROM case_consent
),
protected(table_name) AS (
    VALUES
      ('brokerage_initial_activations'),
      ('central_organization_beneficiary_grants'),
      ('organization_beneficiary_roster_key'),
      ('organization_beneficiary_roster'),
      ('organization_beneficiary_account_consents'),
      ('central_bank_brokerage_relationships'),
      ('bank_loan_plan_brokerage_bindings'),
      ('credit_application_brokerage_bindings'),
      ('brokerage_employee_agreement_grants'),('brokerage_employee_profit_grants'),
      ('brokerage_employee_role_issuances'),
      ('scoped_partner_employee_role_issuances'),('scoped_partner_employee_plan_grants'),
      ('brokerage_monthly_profit_reports'),('brokerage_monthly_profit_payment_requests'),
      ('brokerage_confirmed_resource_movements'),('brokerage_confirmed_profit_receipts'),
      ('shared_confirmed_admin_payments'),('shared_confirmed_bank_payments'),('shared_confirmed_organization_payments'),
      ('structured_collection_fenced_contracts'),('structured_monthly_collection_read'),('structured_monthly_collection_requests'),('structured_monthly_payout_read'),('structured_monthly_payout_requests'),
      ('bank_funding_payment_requests'),('bank_funding_legacy_overlap_evidence'),('bank_funding_payment_claim_keys'),('bank_funding_any_approved_instruction_keys'),
      ('bound_initial_contribution_requests'),('bound_initial_contribution_cases'),('bound_membership_confirmed_receipts'),('bound_initial_contribution_membership'),('bound_initial_contribution_receipts'),('bound_initial_contribution_fence'),('bound_initial_contribution_claim_keys')
    UNION ALL SELECT table_name FROM case_consent
),
disabled_payment(table_name) AS (
    -- Deliberately ungranted by migrations. This release only prepares schema;
    -- active authority/finalizer/provider/worker remain blocked.
    VALUES
      ('approved_payment_execution_claims'),
      ('provider_payment_account_registry_key'),
      ('provider_payment_accounts'),
      ('provider_payment_account_bindings'),
      ('monthly_payment_leg_plans'),
      ('monthly_payment_legs'),('brokerage_confirmed_approved_payment_evidence'),('brokerage_current_profit_resource_snapshots'),('shared_confirmed_payment_case_context'),('shared_confirmed_payment_organization_context'),
      ('monthly_contract_route_guards'),('structured_contract_payer_terms'),('structured_contract_payer_months')
),
objects AS (
    SELECT name AS table_name,to_regclass(format('public.%I',name)) AS oid
    FROM (
        SELECT table_name AS name FROM required_table
        UNION SELECT table_name FROM required_column
        UNION SELECT table_name FROM protected
        UNION SELECT table_name FROM disabled_payment
    ) AS names
),
columns AS (
    SELECT o.table_name,o.oid,a.attname AS column_name,a.attnum
    FROM objects o JOIN pg_attribute a ON a.attrelid=o.oid
    WHERE a.attnum>0 AND NOT a.attisdropped
),
forbidden_table AS (
    SELECT p.table_name, v.privilege_name
      FROM protected p CROSS JOIN
       (VALUES ('UPDATE'),('DELETE'),('TRUNCATE'),('TRIGGER'),('REFERENCES')) v(privilege_name)
    UNION ALL
    SELECT 'brokerage_initial_activations','INSERT'
    UNION ALL SELECT 'brokerage_confirmed_resource_movements','INSERT'
    UNION ALL SELECT 'brokerage_confirmed_profit_receipts','INSERT'
    UNION ALL SELECT 'shared_confirmed_admin_payments','INSERT'
    UNION ALL SELECT 'shared_confirmed_bank_payments','INSERT'
    UNION ALL SELECT 'shared_confirmed_organization_payments','INSERT'
    UNION ALL SELECT 'structured_collection_fenced_contracts','INSERT'
    UNION ALL SELECT 'structured_monthly_collection_read','INSERT'
    UNION ALL SELECT 'structured_monthly_payout_read','INSERT'
    UNION ALL SELECT 'bound_initial_contribution_cases','INSERT'
    UNION ALL SELECT 'bound_membership_confirmed_receipts','INSERT'
    UNION ALL SELECT 'bound_initial_contribution_membership','INSERT'
    UNION ALL SELECT 'bound_initial_contribution_receipts','INSERT'
    UNION ALL SELECT 'bound_initial_contribution_fence','INSERT'
    UNION ALL SELECT 'bound_initial_contribution_claim_keys','INSERT'
    UNION ALL SELECT 'bank_funding_legacy_overlap_evidence','INSERT'
    UNION ALL SELECT 'bank_funding_payment_claim_keys','INSERT'
    UNION ALL SELECT 'bank_funding_any_approved_instruction_keys','INSERT'
),
forbidden_column AS (
    -- No protected table gets any UPDATE column outside its exact reviewed set.
    SELECT c.table_name,c.oid,c.attnum,'UPDATE'::text AS privilege_name
    FROM columns c JOIN protected p ON p.table_name=c.table_name
    WHERE NOT EXISTS (
        SELECT 1 FROM required_column q WHERE q.table_name=c.table_name
         AND q.column_name=c.column_name AND q.privilege_name='UPDATE'
    )
    UNION ALL
    -- Initial activation's INSERT is also intentionally column-scoped.
    SELECT c.table_name,c.oid,c.attnum,'INSERT'
    FROM columns c WHERE c.table_name='brokerage_initial_activations'
      AND NOT EXISTS (
        SELECT 1 FROM required_column q WHERE q.table_name=c.table_name AND
          q.column_name=c.column_name AND q.privilege_name='INSERT'
    )
),
disabled_table_privileges AS (
    SELECT o.oid,v.privilege_name
    FROM objects o JOIN disabled_payment d ON d.table_name=o.table_name
    CROSS JOIN (VALUES ('SELECT'),('INSERT'),('UPDATE'),('DELETE'),('TRUNCATE'),('TRIGGER'),('REFERENCES')) v(privilege_name)
),
disabled_column_privileges AS (
    SELECT o.oid,v.privilege_name
    FROM objects o JOIN disabled_payment d ON d.table_name=o.table_name
    CROSS JOIN (VALUES ('SELECT'),('INSERT'),('UPDATE'),('REFERENCES')) v(privilege_name)
)
SELECT 'acceptance_required_objects_missing' AS check_code,count(*)::bigint AS violations
    FROM objects WHERE oid IS NULL
UNION ALL
SELECT 'acceptance_required_table_privileges_missing',count(*)::bigint
    FROM required_table r JOIN objects o ON o.table_name=r.table_name
    WHERE NOT coalesce(has_table_privilege(current_user,o.oid,r.privilege_name),false)
UNION ALL
SELECT 'acceptance_required_column_privileges_missing',count(*)::bigint
    FROM required_column r LEFT JOIN columns c
      ON c.table_name=r.table_name AND c.column_name=r.column_name
    WHERE NOT coalesce(has_column_privilege(current_user,c.oid,c.attnum,r.privilege_name),false)
UNION ALL
SELECT 'acceptance_forbidden_table_privileges',count(*)::bigint
    FROM forbidden_table f JOIN objects o ON o.table_name=f.table_name
    WHERE coalesce(has_table_privilege(current_user,o.oid,f.privilege_name),false)
UNION ALL
SELECT 'acceptance_forbidden_column_privileges',count(*)::bigint
    FROM forbidden_column f
    WHERE coalesce(has_column_privilege(current_user,f.oid,f.attnum,f.privilege_name),false)
UNION ALL
SELECT 'disabled_payment_tables_access',
    ((SELECT count(*) FROM disabled_table_privileges d WHERE coalesce(has_table_privilege(current_user,d.oid,d.privilege_name),false)) +
    (SELECT count(*) FROM disabled_column_privileges d WHERE coalesce(has_any_column_privilege(current_user,d.oid,d.privilege_name),false)))::bigint
UNION ALL
-- Presence marker rather than a violation count: the offline verifier binds
-- this to whether the exact candidate migration history includes 144700.
SELECT 'case_consent_present',count(*)::bigint FROM case_consent
ORDER BY check_code;

ROLLBACK;
