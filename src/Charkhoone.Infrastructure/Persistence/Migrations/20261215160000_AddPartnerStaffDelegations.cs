using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215160000_AddPartnerStaffDelegations")]
public sealed class AddPartnerStaffDelegations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_bank_staff_delegations (
            "NominationId" uuid PRIMARY KEY REFERENCES central_bank_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" character varying(256) NOT NULL,
            "CanList" boolean NOT NULL,
            "CanNominate" boolean NOT NULL,
            "CanCancel" boolean NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamp with time zone NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamp with time zone,
            CHECK ("CanList" OR "CanNominate" OR "CanCancel"),
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR
                   ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        CREATE TABLE central_organization_staff_delegations (
            "NominationId" uuid PRIMARY KEY REFERENCES central_organization_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" character varying(256) NOT NULL,
            "CanList" boolean NOT NULL,
            "CanNominate" boolean NOT NULL,
            "CanCancel" boolean NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamp with time zone NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamp with time zone,
            CHECK ("CanList" OR "CanNominate" OR "CanCancel"),
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR
                   ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        """);
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "central_organization_staff_delegations");
        migrationBuilder.DropTable(name: "central_bank_staff_delegations");
    }
}
