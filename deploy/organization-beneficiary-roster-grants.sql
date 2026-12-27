-- No DELETE or overwrite of a beneficiary identity or its original authorization.
GRANT SELECT, INSERT ON TABLE public.organization_beneficiary_roster_key TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.central_organization_beneficiary_grants TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.central_organization_beneficiary_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.organization_beneficiary_roster TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.organization_beneficiary_roster TO :"app_role";
-- Completion is guarded by exact active organization, member, national digest and
-- one-time absent mobile binding. No grants to change national ID, original actor/time or organization.
GRANT UPDATE ("FirstName","LastName","MobileDigest","MobileLastFour") ON TABLE public.organization_beneficiary_roster TO :"app_role";
-- Separate consent evidence, no overwrite of the account or roster binding.
GRANT SELECT, INSERT ON TABLE public.organization_beneficiary_account_consents TO :"app_role";
GRANT UPDATE ("RevokedAtUtc") ON TABLE public.organization_beneficiary_account_consents TO :"app_role";
