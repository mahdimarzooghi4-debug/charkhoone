-- Apply as migration owner, to the exact API runtime role after the additive migration.
GRANT SELECT, INSERT ON TABLE public.customer_profile_national_id TO :"app_role";
GRANT UPDATE (ciphertext,updated_at) ON TABLE public.customer_profile_national_id TO :"app_role";
