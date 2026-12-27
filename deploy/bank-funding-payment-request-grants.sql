-- Default-off preview of exact semantic bank funding requests only.
-- No provider mandate, account/debit authority, transfer, claim or ledger write grants.
GRANT SELECT, INSERT ON public.bank_funding_payment_requests TO :"app_role";
GRANT SELECT ON public.bank_funding_legacy_overlap_evidence, public.bank_funding_payment_claim_keys,
    public.bank_funding_any_approved_instruction_keys TO :"app_role";
GRANT EXECUTE ON FUNCTION public.bank_funding_request_is_current(public.bank_funding_payment_requests) TO :"app_role";
