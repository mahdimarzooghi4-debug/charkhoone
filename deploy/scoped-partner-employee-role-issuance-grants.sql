-- Fixed ordinary bank/organization employee provider-role evidence only.
GRANT SELECT, INSERT ON TABLE scoped_partner_employee_role_issuances TO :"app_role";
GRANT UPDATE ("UpdatedAtUtc","State") ON TABLE scoped_partner_employee_role_issuances TO :"app_role";
