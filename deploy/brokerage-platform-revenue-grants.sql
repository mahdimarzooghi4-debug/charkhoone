-- Apply only to the exact Charkhoone runtime role after successful migration and review.
GRANT SELECT, INSERT ON TABLE public.brokerage_platform_revenue_requests TO :"app_role";
GRANT SELECT ON TABLE public.brokerage_platform_revenue_read TO :"app_role";
