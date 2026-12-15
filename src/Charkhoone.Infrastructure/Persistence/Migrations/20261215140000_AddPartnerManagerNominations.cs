using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215140000_AddPartnerManagerNominations")]
public sealed class AddPartnerManagerNominations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_bank_manager_nominations (
            "Id" uuid PRIMARY KEY,
            "PartnerId" uuid NOT NULL REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "UserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "NominatedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "NominatedAtUtc" timestamp with time zone NOT NULL,
            "CancelledBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "CancelledAtUtc" timestamp with time zone,
            CHECK ("UserId" <> "NominatedBy"),
            CHECK (("CancelledBy" IS NULL AND "CancelledAtUtc" IS NULL) OR
                   ("CancelledBy" IS NOT NULL AND "CancelledAtUtc" IS NOT NULL))
        );
        CREATE UNIQUE INDEX ux_bank_pending_nomination
            ON central_bank_manager_nominations ("PartnerId") WHERE "CancelledAtUtc" IS NULL;
        CREATE TABLE central_organization_manager_nominations (
            "Id" uuid PRIMARY KEY,
            "PartnerId" uuid NOT NULL REFERENCES central_organization_directory("Id") ON DELETE RESTRICT,
            "UserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "NominatedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "NominatedAtUtc" timestamp with time zone NOT NULL,
            "CancelledBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "CancelledAtUtc" timestamp with time zone,
            CHECK ("UserId" <> "NominatedBy"),
            CHECK (("CancelledBy" IS NULL AND "CancelledAtUtc" IS NULL) OR
                   ("CancelledBy" IS NOT NULL AND "CancelledAtUtc" IS NOT NULL))
        );
        CREATE UNIQUE INDEX ux_organization_pending_nomination
            ON central_organization_manager_nominations ("PartnerId") WHERE "CancelledAtUtc" IS NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "central_organization_manager_nominations");
        migrationBuilder.DropTable(name: "central_bank_manager_nominations");
    }
}
