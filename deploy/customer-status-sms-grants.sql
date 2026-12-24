-- Apply only after migration, using the migration owner and exact runtime role.
-- No direct INSERT or DELETE: the security-definer trigger queues committed state changes.
GRANT SELECT ON TABLE public.customer_status_sms TO :"app_role";
GRANT UPDATE (state,processed_at,provider_message_id) ON TABLE public.customer_status_sms TO :"app_role";
