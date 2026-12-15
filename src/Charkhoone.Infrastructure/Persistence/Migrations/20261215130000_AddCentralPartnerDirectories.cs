using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215130000_AddCentralPartnerDirectories")]
public sealed class AddCentralPartnerDirectories : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_bank_directory (
            "Id" uuid PRIMARY KEY,
            "BankId" character varying(128) COLLATE "C" NOT NULL UNIQUE,
            "Name" character varying(120) NOT NULL
        );
        CREATE TABLE central_organization_directory (
            "Id" uuid PRIMARY KEY,
            "Name" character varying(120) NOT NULL
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "central_organization_directory");
        migrationBuilder.DropTable(name: "central_bank_directory");
    }
}
