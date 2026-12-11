using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261211160000_AddKhodnevisCaseReviews")]
public sealed class AddKhodnevisCaseReviews : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE khodnevis_case_reviews (
            "CreditApplicationId" uuid PRIMARY KEY REFERENCES credit_applications("Id") ON DELETE RESTRICT,
            "TrackingCode" character varying(13) NOT NULL CHECK ("TrackingCode" ~ '^[0-9]{13}$'),
            "Fingerprint" character varying(64) NOT NULL CHECK ("Fingerprint" ~ '^[0-9A-F]{64}$'),
            "BankId" character varying(128) NOT NULL,
            "PlanId" uuid NOT NULL,
            "PlanVersion" character varying(64) NOT NULL,
            "Status" character varying(14) NOT NULL DEFAULT 'pending',
            "SubmittedAtUtc" timestamp with time zone NOT NULL,
            "AssignedAnalystId" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "AssignedById" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "AssignedAtUtc" timestamp with time zone,
            "ReviewedById" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "ReviewedAtUtc" timestamp with time zone,
            "Reason" character varying(30),
            CHECK (("AssignedAnalystId" IS NULL AND "AssignedById" IS NULL AND "AssignedAtUtc" IS NULL)
                OR ("AssignedAnalystId" IS NOT NULL AND "AssignedById" IS NOT NULL AND "AssignedAtUtc" IS NOT NULL
                    AND "AssignedAnalystId" <> "AssignedById")),
            CHECK (("Status" = 'pending' AND "ReviewedById" IS NULL AND "ReviewedAtUtc" IS NULL AND "Reason" IS NULL)
                OR ("Status" IN ('valid', 'invalid', 'unavailable') AND "ReviewedById" IS NOT NULL
                    AND "ReviewedAtUtc" IS NOT NULL AND "AssignedAnalystId" IS NOT NULL
                    AND "ReviewedById" = "AssignedAnalystId"
                    AND (("Status" = 'valid' AND "Reason" IS NULL)
                        OR ("Status" = 'invalid' AND "Reason" IS NOT NULL
                            AND "Reason" IN ('registry_not_found', 'record_mismatch'))
                        OR ("Status" = 'unavailable' AND "Reason" IS NOT NULL
                            AND "Reason" IN ('registry_unavailable', 'inquiry_inconclusive')))))
        );
        CREATE INDEX ix_khodnevis_case_reviews_analyst ON khodnevis_case_reviews ("AssignedAnalystId", "BankId");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "khodnevis_case_reviews");
}
