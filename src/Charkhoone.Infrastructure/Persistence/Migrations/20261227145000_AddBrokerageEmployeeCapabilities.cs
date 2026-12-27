using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227145000_AddBrokerageEmployeeCapabilities")]
public sealed class AddBrokerageEmployeeCapabilities : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE brokerage_employee_agreement_grants (
            "Id" uuid PRIMARY KEY,
            "BrokerageId" uuid NOT NULL REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "EmployeeUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "EmployeeSubject" text NOT NULL,
            "EmployeeMembershipUpdatedAtUtc" timestamptz NOT NULL,
            "ManagerUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "ManagerSubject" text NOT NULL,
            "ManagerMembershipUpdatedAtUtc" timestamptz NOT NULL,
            "UpstreamAuthorizedAtUtc" timestamptz NOT NULL,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedAtUtc" timestamptz,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            CHECK ("EmployeeUserId"<>"ManagerUserId" AND "EmployeeSubject"<>'' AND "ManagerSubject"<>''),
            CHECK (("RevokedAtUtc" IS NULL)=("RevokedBy" IS NULL)),
            CHECK ("RevokedAtUtc" IS NULL OR "RevokedAtUtc">="AuthorizedAtUtc")
        );
        CREATE UNIQUE INDEX uq_brokerage_employee_agreement_active
          ON brokerage_employee_agreement_grants("BrokerageId","EmployeeUserId") WHERE "RevokedAtUtc" IS NULL;
        CREATE INDEX ix_brokerage_employee_agreement_history
          ON brokerage_employee_agreement_grants("BrokerageId","EmployeeUserId","AuthorizedAtUtc");

        CREATE TABLE brokerage_employee_role_issuances (
            "ProvisioningId" uuid PRIMARY KEY REFERENCES central_account_provisioning("Id") ON DELETE RESTRICT,
            "BrokerageId" uuid NOT NULL REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "EmployeeUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "Subject" uuid NOT NULL,
            "RequestedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "RequestedAtUtc" timestamptz NOT NULL,
            "UpdatedAtUtc" timestamptz NOT NULL,
            "State" text NOT NULL CHECK ("State" IN ('pending','assigned','unknown')),
            CHECK ("UpdatedAtUtc">="RequestedAtUtc")
        );
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM brokerage_employee_agreement_grants) OR EXISTS(SELECT 1 FROM brokerage_employee_role_issuances)
          THEN RAISE EXCEPTION 'Cannot remove brokerage employee capability evidence'; END IF; END $$;
        DROP TABLE brokerage_employee_role_issuances;
        DROP TABLE brokerage_employee_agreement_grants;
        """);
}
