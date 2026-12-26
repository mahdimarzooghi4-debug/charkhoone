-- Draft opt-in; run as migration owner only after operator review.
-- psql -v ON_ERROR_STOP=1 -1 -v app_role=... -f this-file
GRANT SELECT, INSERT ON TABLE public.central_bank_plan_authoring_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.central_bank_plan_authoring_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.central_bank_plan_drafts TO :"app_role";
GRANT UPDATE ("Title", "InterestTerms", "PublishedBy", "PublishedAtUtc") ON TABLE public.central_bank_plan_drafts TO :"app_role";
GRANT INSERT ON TABLE public.bank_loan_plan_versions TO :"app_role";
GRANT UPDATE ("Status") ON TABLE public.bank_loan_plan_versions TO :"app_role";
-- Existing scoped directory reads/locks, plan reads and audit insert must already be authorized.
