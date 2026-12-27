-- Exact scoped profit reporting grants only. No provider, transfer or ledger write authority.
GRANT SELECT, INSERT ON TABLE public.brokerage_employee_profit_grants TO :"app_role";
GRANT UPDATE ("RevokedAtUtc", "RevokedBy") ON TABLE public.brokerage_employee_profit_grants TO :"app_role";
GRANT EXECUTE ON FUNCTION public.brokerage_profit_grant_scope_current(uuid,uuid,text,uuid,timestamptz,uuid,text,uuid,timestamptz) TO :"app_role";
GRANT EXECUTE ON FUNCTION public.brokerage_profit_employee_grant_current(uuid,uuid,text) TO :"app_role";
