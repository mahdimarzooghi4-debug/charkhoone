-- Exact read projection and declaration/request records. No execution or ledger write grants.
GRANT SELECT ON TABLE public.brokerage_confirmed_resource_movements, public.brokerage_confirmed_profit_receipts TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.brokerage_monthly_profit_reports, public.brokerage_monthly_profit_payment_requests TO :"app_role";
