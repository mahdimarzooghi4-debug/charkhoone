using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215170000_AddInternalStaffRegistry")]
public sealed class AddInternalStaffRegistry : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE internal_staff_nominations (
            "Id" uuid PRIMARY KEY,
            "UserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "Subject" character varying(256) NOT NULL,
            "NominatedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "NominatedAtUtc" timestamp with time zone NOT NULL,
            "CancelledBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "CancelledAtUtc" timestamp with time zone,
            CHECK ("UserId" <> "NominatedBy"),
            CHECK (("CancelledBy" IS NULL AND "CancelledAtUtc" IS NULL) OR
                   ("CancelledBy" IS NOT NULL AND "CancelledAtUtc" IS NOT NULL))
        );
        CREATE UNIQUE INDEX ux_internal_pending_staff_nomination
            ON internal_staff_nominations ("UserId") WHERE "CancelledAtUtc" IS NULL;
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "internal_staff_nominations");
}
