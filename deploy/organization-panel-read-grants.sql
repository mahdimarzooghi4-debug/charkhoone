GRANT SELECT, INSERT ON TABLE public.central_organization_read_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.central_organization_read_grants TO :"app_role";
-- Existing organization-directory locks, nomination/provisioning/users reads, plans and audit insert required.
