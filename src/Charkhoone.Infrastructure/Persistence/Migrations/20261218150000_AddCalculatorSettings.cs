using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218150000_AddCalculatorSettings")]
public sealed class AddCalculatorSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        INSERT INTO admin_runtime_settings ("Key","Revision","Value") VALUES
            ('calculator',1,'{"minDepositRial":0,"maxDepositRial":1000000000000000,"minRentRial":0,"maxRentRial":1000000000000000,"conversionRatio":0.03}');
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM admin_runtime_settings WHERE "Key"='calculator' AND "Revision">1) THEN
            RAISE EXCEPTION 'Export calculator settings before rollback';
          END IF;
        END; $$;
        DELETE FROM admin_runtime_settings WHERE "Key"='calculator';
        """);
}
