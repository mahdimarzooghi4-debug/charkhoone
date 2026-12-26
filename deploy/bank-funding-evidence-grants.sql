-- Run only against the reviewed Charkhoone application database, using the established
-- migration/bootstrap role. Pass psql -v app_role=<existing least-privilege app role>.
-- Existing evidence/identity/financial table permissions remain unchanged.
GRANT SELECT, INSERT ON TABLE public.central_bank_funding_evidence_grants TO :"app_role";
GRANT UPDATE ("RevokedBy","RevokedAtUtc") ON TABLE public.central_bank_funding_evidence_grants TO :"app_role";
