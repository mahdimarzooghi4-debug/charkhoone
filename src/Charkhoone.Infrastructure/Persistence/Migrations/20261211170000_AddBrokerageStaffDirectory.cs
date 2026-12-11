using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261211170000_AddBrokerageStaffDirectory")]
public sealed class AddBrokerageStaffDirectory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE brokerage_partners (
            "Id" uuid PRIMARY KEY,
            "Name" character varying(120) NOT NULL,
            "IsActive" boolean NOT NULL DEFAULT false
        );
        CREATE TABLE brokerage_staff (
            "BrokerageId" uuid NOT NULL REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "UserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "Role" character varying(20),
            "IsActive" boolean NOT NULL DEFAULT false,
            "UpdatedAtUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("BrokerageId", "UserId"),
            CONSTRAINT ck_brokerage_staff_role CHECK (
                ("Role" IS NULL AND NOT "IsActive") OR
                ("Role" IS NOT NULL AND "Role"::text = ANY (ARRAY['manager', 'viewer', 'operations']::text[]))
            )
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "brokerage_staff");
        migrationBuilder.DropTable(name: "brokerage_partners");
    }
}
