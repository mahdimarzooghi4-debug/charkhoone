-- Employee capabilities are independent from manager and financial transfer grants.
GRANT SELECT, INSERT ON TABLE brokerage_employee_agreement_grants TO :"app_role";
GRANT UPDATE ("RevokedAtUtc","RevokedBy") ON TABLE brokerage_employee_agreement_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE brokerage_employee_role_issuances TO :"app_role";
GRANT UPDATE ("UpdatedAtUtc","State") ON TABLE brokerage_employee_role_issuances TO :"app_role";
