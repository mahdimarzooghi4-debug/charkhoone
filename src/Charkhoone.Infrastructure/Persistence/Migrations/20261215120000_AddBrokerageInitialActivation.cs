using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215120000_AddBrokerageInitialActivation")]
public sealed class AddBrokerageInitialActivation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE brokerage_initial_activations (
            "BrokerageId" uuid PRIMARY KEY REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "UserId" uuid NOT NULL,
            "Subject" character varying(256) NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamp with time zone NOT NULL,
            "State" character varying(16) NOT NULL,
            "ResolvedAtUtc" timestamp with time zone,
            FOREIGN KEY ("BrokerageId", "UserId") REFERENCES brokerage_staff("BrokerageId", "UserId") ON DELETE RESTRICT,
            CHECK ("UserId" <> "AuthorizedBy"),
            CHECK (("State" = 'pending' AND "ResolvedAtUtc" IS NULL) OR
                   (("State" = 'consumed' OR "State" = 'cancelled') AND "ResolvedAtUtc" IS NOT NULL))
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "brokerage_initial_activations");
}
