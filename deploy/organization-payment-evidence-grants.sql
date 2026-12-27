-- Existing central organization and issuer bank directory reads, row locks,
-- exact current nomination/provisioning/read-grant reads and audit insert required.
-- Existing manual_payment_evidence SELECT/INSERT only; do not extend financial/ledger rights.
GRANT SELECT, INSERT ON TABLE public.organization_payment_evidence_grants TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.organization_payment_evidence_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.organization_payment_evidence_submissions TO :"app_role";
