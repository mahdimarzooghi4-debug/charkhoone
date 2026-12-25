-- Draft, do not apply without separate bank read activation approval.
-- Run as migration owner with the actual application role: psql -v ON_ERROR_STOP=1 -1 -v app_role=... -f this-file
GRANT SELECT, INSERT ON TABLE public.central_bank_read_summary_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.central_bank_read_summary_grants TO :"app_role";
-- Existing directory/manager reads and parent row locks, users reads, exact plan
-- and applications reads, and audit INSERT must already be authorized for that role.
