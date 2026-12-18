-- Apply ONLY after the migrations in PR 281, with the Charkhoone DB owner.
-- psql -v ON_ERROR_STOP=1 -1 -v app_role=<actual API runtime role> -f this-file
-- No ownership, schema CREATE, GRANT OPTION, or journal write privileges are granted.
GRANT SELECT ON TABLE ledger_accounts, journal_entries, journal_lines,
    central_bank_directory, brokerage_partners TO :"app_role";
GRANT SELECT, INSERT ON TABLE partner_revenue_agreements, membership_purchase_snapshots, membership_usages TO :"app_role";
GRANT SELECT, UPDATE ON TABLE admin_runtime_settings TO :"app_role";
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE membership_plan_catalog TO :"app_role";
GRANT INSERT ON TABLE audit_events TO :"app_role";

-- Verify the intended grant paths; all rows must be true.
SELECT tbl, privilege, has_table_privilege(:'app_role', tbl, privilege) AS allowed
FROM (VALUES
 ('ledger_accounts','SELECT'),('journal_entries','SELECT'),('journal_lines','SELECT'),
 ('central_bank_directory','SELECT'),('brokerage_partners','SELECT'),
 ('partner_revenue_agreements','SELECT'),('partner_revenue_agreements','INSERT'),
 ('membership_purchase_snapshots','SELECT'),('membership_purchase_snapshots','INSERT'),
 ('membership_usages','SELECT'),('membership_usages','INSERT'),
 ('admin_runtime_settings','SELECT'),('admin_runtime_settings','UPDATE'),
 ('membership_plan_catalog','SELECT'),('membership_plan_catalog','INSERT'),
 ('membership_plan_catalog','UPDATE'),('membership_plan_catalog','DELETE'),
 ('audit_events','INSERT')
) AS required(tbl,privilege);
