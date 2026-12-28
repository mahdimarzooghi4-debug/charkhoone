-- Exact employee plan read authorization, no plan mutation or financial authority.
GRANT SELECT, INSERT ON TABLE public.scoped_partner_employee_plan_grants TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.scoped_partner_employee_plan_grants TO :"app_role";
