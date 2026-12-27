-- Apply only as migration owner after scope review; actual runtime role required.
GRANT SELECT, INSERT ON TABLE public.brokerage_documentary_grants, public.brokerage_documentary_evidence TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.brokerage_documentary_grants TO :"app_role";
-- Reuse existing manual_payment_evidence SELECT/INSERT and audit_events INSERT, bank/partner/user reads and existing brokerage parent-row lock.
