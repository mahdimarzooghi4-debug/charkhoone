GRANT SELECT, INSERT ON TABLE public.central_organization_read_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.central_organization_read_grants TO :"app_role";
-- Existing organization-directory locks, nomination/provisioning/users reads, plans and audit insert required.

-- Required by the actual scoped organization overview's plan assignment join.
GRANT SELECT ON TABLE public.bank_loan_plan_organizations TO :"app_role";
SELECT has_table_privilege(:'app_role','public.bank_loan_plan_organizations','SELECT') AS organization_plan_read_ready;
