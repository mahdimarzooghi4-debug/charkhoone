-- Existing organization-directory row locks, plan-version reads/row share lock,
-- exact nomination+provisioning reads, and audit INSERT are prerequisites.
GRANT SELECT, INSERT ON TABLE public.organization_plan_acceptance_grants TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.organization_plan_acceptance_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.organization_plan_acceptances TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.organization_plan_acceptances TO :"app_role";
