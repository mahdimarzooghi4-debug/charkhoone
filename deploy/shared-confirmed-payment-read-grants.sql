-- Role-specific confirmed-payment reads only; no raw execution/account/ledger or provider access.
GRANT SELECT ON TABLE public.shared_confirmed_admin_payments, public.shared_confirmed_bank_payments, public.shared_confirmed_organization_payments TO :"app_role";
