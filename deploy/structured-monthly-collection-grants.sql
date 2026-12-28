-- Fence check is required by existing legacy provisioning even with collection UI disabled.
-- Apply SELECT on the fence view to every actual role that runs legacy schedule provisioning.
GRANT SELECT ON TABLE public.structured_collection_fenced_contracts, public.structured_monthly_collection_read TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.structured_monthly_collection_requests TO :"app_role";
-- No raw route guard, provider, account, claim, ledger or outbox grants.
