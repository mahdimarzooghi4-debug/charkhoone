-- Default-off semantic initial contribution/placement only; no provider,
-- authority, account, claim, external transaction or ledger write grant.
GRANT SELECT, INSERT ON public.bound_initial_contribution_requests TO :"app_role";
GRANT SELECT ON public.bound_initial_contribution_cases,public.bound_membership_confirmed_receipts,
    public.bound_initial_contribution_membership,public.bound_initial_contribution_receipts,
    public.bound_initial_contribution_fence,public.bound_initial_contribution_claim_keys TO :"app_role";
GRANT EXECUTE ON FUNCTION public.bound_initial_contribution_request_is_current(public.bound_initial_contribution_requests) TO :"app_role";
