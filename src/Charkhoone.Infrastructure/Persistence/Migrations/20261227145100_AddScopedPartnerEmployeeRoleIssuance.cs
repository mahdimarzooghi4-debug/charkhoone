using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227145100_AddScopedPartnerEmployeeRoleIssuance")]
public sealed class AddScopedPartnerEmployeeRoleIssuance : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE scoped_partner_employee_role_issuances (
            "ProvisioningId" uuid PRIMARY KEY REFERENCES central_account_provisioning("Id") ON DELETE RESTRICT,
            "BankId" uuid REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "OrganizationId" uuid REFERENCES central_organization_directory("Id") ON DELETE RESTRICT,
            "EmployeeUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "Subject" uuid NOT NULL,
            "RequestedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "RequestedAtUtc" timestamptz NOT NULL,
            "UpdatedAtUtc" timestamptz NOT NULL,
            "State" text NOT NULL CHECK ("State" IN ('pending','assigned','unknown')),
            CHECK (num_nonnulls("BankId","OrganizationId")=1),
            CHECK ("UpdatedAtUtc">="RequestedAtUtc")
        );
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM scoped_partner_employee_role_issuances)
          THEN RAISE EXCEPTION 'Cannot remove scoped partner employee role issuance evidence'; END IF; END $$;
        DROP TABLE scoped_partner_employee_role_issuances;
        """);
}
