using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227160000_AddScopedPartnerEmployeePlanGrants")]
public sealed class AddScopedPartnerEmployeePlanGrants : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE scoped_partner_employee_plan_grants (
            "Id" uuid PRIMARY KEY,
            "Capability" text NOT NULL CHECK ("Capability" IN ('plans','requests','cases','roster','roster-register')),
            "BankId" uuid REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "OrganizationId" uuid REFERENCES central_organization_directory("Id") ON DELETE RESTRICT,
            "EmployeeNominationId" uuid NOT NULL,
            "EmployeeProvisioningId" uuid NOT NULL REFERENCES central_account_provisioning("Id") ON DELETE RESTRICT,
            "EmployeeSubject" uuid NOT NULL,
            "EmployeeUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "ManagerNominationId" uuid NOT NULL,
            "ManagerProvisioningId" uuid NOT NULL REFERENCES central_account_provisioning("Id") ON DELETE RESTRICT,
            "ManagerSubject" uuid NOT NULL,
            "ManagerUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "DelegationAtUtc" timestamptz NOT NULL,
            "ReadAtUtc" timestamptz NOT NULL,
            "PlanAtUtc" timestamptz,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (num_nonnulls("BankId","OrganizationId")=1),
            CHECK ("Capability"='plans' OR ("BankId" IS NOT NULL AND "Capability"='requests') OR ("OrganizationId" IS NOT NULL AND "Capability" IN ('cases','roster','roster-register'))),
            CHECK (("OrganizationId" IS NOT NULL AND "Capability"='plans')=("PlanAtUtc" IS NULL)),
            CHECK ("EmployeeUserId"<>"ManagerUserId" AND "EmployeeSubject"<>"ManagerSubject"),
            CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL))
        );
        CREATE UNIQUE INDEX ux_employee_bank_plan_grant ON scoped_partner_employee_plan_grants
            ("BankId","EmployeeNominationId","Capability") WHERE "BankId" IS NOT NULL AND "RevokedAtUtc" IS NULL;
        CREATE UNIQUE INDEX ux_employee_org_plan_grant ON scoped_partner_employee_plan_grants
            ("OrganizationId","EmployeeNominationId","Capability") WHERE "OrganizationId" IS NOT NULL AND "RevokedAtUtc" IS NULL;
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM scoped_partner_employee_plan_grants)
          THEN RAISE EXCEPTION 'Cannot remove employee plan grant evidence'; END IF; END $$;
        DROP TABLE scoped_partner_employee_plan_grants;
        """);
}
