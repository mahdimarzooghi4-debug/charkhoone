-- Exact applicant consent and scoped case projection. No mutation of captured terms,
-- acceptance, customer identity, plan publication or financial/ledger data.
GRANT SELECT, INSERT ON TABLE public.organization_case_plan_consents TO :"app_role";
GRANT UPDATE ("WithdrawnAtUtc") ON TABLE public.organization_case_plan_consents TO :"app_role";
