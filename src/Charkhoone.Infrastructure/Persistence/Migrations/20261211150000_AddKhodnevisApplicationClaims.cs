using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261211150000_AddKhodnevisApplicationClaims")]
public sealed class AddKhodnevisApplicationClaims : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Dedicated SQL registry: application code may claim, but must never reassign
        // or release a code automatically. Earlier generic evidence has no verified code.
        migrationBuilder.Sql("""
            CREATE TABLE khodnevis_application_claims (
                "Fingerprint" character varying(64) PRIMARY KEY,
                "CreditApplicationId" uuid NOT NULL UNIQUE
                    REFERENCES credit_applications("Id") ON DELETE RESTRICT,
                CONSTRAINT ck_khodnevis_claim_fingerprint CHECK ("Fingerprint" ~ '^[0-9A-F]{64}$')
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "khodnevis_application_claims");
}
