-- Additive narrow privilege; no rewrite permission on name, category or scope.
GRANT SELECT ("StaffDisplayName"), INSERT ("StaffDisplayName") ON TABLE central_account_provisioning TO :"app_role";
