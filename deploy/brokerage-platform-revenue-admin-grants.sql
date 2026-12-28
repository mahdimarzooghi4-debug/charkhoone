-- Exact additive grants after successful migration and operator review.
GRANT SELECT, INSERT ON TABLE public.brokerage_platform_revenue_declarations TO :"app_role";
GRANT SELECT ON TABLE public.brokerage_platform_revenue_declaration_read TO :"app_role";
