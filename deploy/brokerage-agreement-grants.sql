-- Apply only as migration owner after scope review; actual runtime role required.
GRANT SELECT, INSERT ON TABLE public.brokerage_agreement_read_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.brokerage_agreement_read_grants TO :"app_role";
-- Existing exact brokerage directory, staff, users, partner agreement reads and audit insert required.
