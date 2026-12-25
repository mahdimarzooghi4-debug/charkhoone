using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261225180000_AddBankReadSummaryGrants")]
public sealed class AddBankReadSummaryGrants : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_bank_read_summary_grants (
            "NominationId" uuid NOT NULL REFERENCES central_bank_manager_nominations("Id") ON DELETE RESTRICT,
            "Capability" text NOT NULL CHECK ("Capability" IN ('summary', 'request-references')),
            "Subject" character varying(256) NOT NULL,
            "BankId" character varying(128) NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamp with time zone NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamp with time zone,
            PRIMARY KEY ("NominationId", "Capability"),
            CHECK (length("Subject") > 0 AND length("BankId") > 0),
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR
                   ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        CREATE INDEX ix_bank_read_summary_plan_scope ON bank_loan_plan_versions ("BankId", "PlanId", "Version");
        CREATE INDEX ix_bank_read_summary_app_plan ON credit_applications ("BankLoanPlanId", "BankLoanPlanVersion", "Status");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM central_bank_read_summary_grants) THEN
                    RAISE EXCEPTION 'Cannot remove bank read grant history';
                END IF;
            END $$;
            DROP INDEX ix_bank_read_summary_app_plan;
            DROP INDEX ix_bank_read_summary_plan_scope;
            """);
        migrationBuilder.DropTable(name: "central_bank_read_summary_grants");
    }
}
