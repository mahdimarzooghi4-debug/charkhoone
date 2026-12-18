using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218130000_AddMembershipCatalog")]
public sealed class AddMembershipCatalog : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE membership_plan_catalog (
            "Id" uuid PRIMARY KEY,
            "Revision" integer NOT NULL CHECK ("Revision" > 0),
            "Name" varchar(120) NOT NULL,
            "Uses" integer NOT NULL CHECK ("Uses" BETWEEN 1 AND 100),
            "CapRial" numeric(18,0) NOT NULL CHECK ("CapRial" > 0),
            "FeeRial" numeric(18,0) NOT NULL CHECK ("FeeRial" >= 0),
            "Status" varchar(16) NOT NULL CHECK ("Status"::text IN ('Draft','Published','Suspended'))
        );
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM membership_plan_catalog) THEN
                RAISE EXCEPTION 'Export and review issued catalog records before rollback';
            END IF;
        END; $$;
        DROP TABLE membership_plan_catalog;
        """);
}
