-- Draft opt-in; run as migration owner only after operator review.
-- psql -v ON_ERROR_STOP=1 -1 -v app_role=... -f this-file
GRANT SELECT, INSERT ON TABLE public.central_bank_plan_authoring_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.central_bank_plan_authoring_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.central_bank_plan_drafts TO :"app_role";
GRANT UPDATE ("Title", "InterestTerms", "PublishedBy", "PublishedAtUtc") ON TABLE public.central_bank_plan_drafts TO :"app_role";
GRANT INSERT ON TABLE public.bank_loan_plan_versions TO :"app_role";
GRANT UPDATE ("Status") ON TABLE public.bank_loan_plan_versions TO :"app_role";
-- Existing scoped directory reads/locks, plan reads and audit insert must already be authorized.

-- Bank-plan destination binding is metadata only; no payment authorizations.
-- Existing bank/brokerage/plan/directory grants are independently reviewed.
GRANT SELECT, INSERT ON public.central_bank_brokerage_relationships TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON public.central_bank_brokerage_relationships TO :"app_role";
GRANT UPDATE ("BrokerageRelationshipId") ON public.central_bank_plan_drafts TO :"app_role";
GRANT SELECT, INSERT ON public.bank_loan_plan_brokerage_bindings TO :"app_role";
GRANT SELECT, INSERT ON public.credit_application_brokerage_bindings TO :"app_role";

-- Bank plan agreement binding; financial agreement itself stays immutable.
GRANT SELECT ("Id","BankDirectoryId","BrokerageId","ContractReference","RatePercent","StartsOn","EndsOn") ON public.partner_revenue_agreements TO :"app_role";
GRANT UPDATE ("RevenueAgreementId") ON public.central_bank_plan_drafts TO :"app_role";
GRANT SELECT, INSERT ON public.bank_plan_revenue_agreement_bindings TO :"app_role";
