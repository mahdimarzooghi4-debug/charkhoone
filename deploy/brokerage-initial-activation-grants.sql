-- Charkhoone application runtime only. Required for central authorization and manager confirmation.
-- psql -v ON_ERROR_STOP=1 -1 -v app_role=<actual API runtime role> -f this-file
GRANT SELECT ON TABLE brokerage_initial_activations TO :"app_role";
GRANT INSERT ("BrokerageId","UserId","Subject","AuthorizedBy","AuthorizedAtUtc","State") ON TABLE brokerage_initial_activations TO :"app_role";
GRANT UPDATE ("State","ResolvedAtUtc") ON TABLE brokerage_initial_activations TO :"app_role";
SELECT has_table_privilege(:'app_role','brokerage_initial_activations','SELECT')
   AND has_column_privilege(:'app_role','brokerage_initial_activations','State','INSERT')
   AND has_column_privilege(:'app_role','brokerage_initial_activations','ResolvedAtUtc','UPDATE')
   AND NOT has_table_privilege(:'app_role','brokerage_initial_activations','DELETE') AS activation_runtime_ready;
