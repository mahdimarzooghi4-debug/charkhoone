-- Only the existing exact bank authoring runtime role can edit structured draft details.
GRANT SELECT ("Id","Name") ON TABLE public.central_organization_directory TO :"app_role";
GRANT UPDATE ("DetailsJson") ON TABLE public.central_bank_plan_drafts TO :"app_role";
-- Only after the separate offer publication gate and downstream isolation checks.
GRANT INSERT ON TABLE public.bank_loan_plan_organizations TO :"app_role";
