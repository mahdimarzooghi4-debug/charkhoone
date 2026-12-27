-- Semantic request and narrow read only; no ledger, provider, or account grant.
GRANT SELECT ON public.structured_monthly_payout_read TO :"app_role";
GRANT SELECT, INSERT ON public.structured_monthly_payout_requests TO :"app_role";
