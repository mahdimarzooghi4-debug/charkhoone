using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215180000_AddInternalStaffDirectoryPermissions")]
public sealed class AddInternalStaffDirectoryPermissions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE internal_staff_directory_permissions (
            "NominationId" uuid PRIMARY KEY REFERENCES internal_staff_nominations("Id") ON DELETE RESTRICT,
            "CanReadBanks" boolean NOT NULL,
            "CanReadOrganizations" boolean NOT NULL,
            "CanReadBrokerages" boolean NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamp with time zone NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamp with time zone,
            CHECK ("CanReadBanks" OR "CanReadOrganizations" OR "CanReadBrokerages"),
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR
                   ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "internal_staff_directory_permissions");
}
