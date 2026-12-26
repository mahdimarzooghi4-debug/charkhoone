using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261226190100_AddBankPlanAuthoring")]
public sealed class AddBankPlanAuthoring : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_bank_plan_authoring_grants (
            "NominationId" uuid PRIMARY KEY REFERENCES central_bank_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" character varying(256) NOT NULL,
            "BankId" character varying(128) NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamp with time zone NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamp with time zone,
            CHECK (length("Subject") > 0 AND length("BankId") > 0),
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR
                   ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        CREATE TABLE central_bank_plan_drafts (
            "Id" uuid PRIMARY KEY,
            "PartnerId" uuid NOT NULL REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "BankId" character varying(128) NOT NULL,
            "PlanId" uuid NOT NULL,
            "Version" character varying(64) NOT NULL,
            "SourceVersionId" uuid REFERENCES bank_loan_plan_versions("Id") ON DELETE RESTRICT,
            "Title" character varying(120) NOT NULL,
            "InterestTerms" character varying(500) NOT NULL,
            "CreatedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "CreatedAtUtc" timestamp with time zone NOT NULL,
            "PublishedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "PublishedAtUtc" timestamp with time zone,
            UNIQUE ("PlanId","Version"),
            CHECK (length("BankId") > 0 AND length("Version") > 0
                AND length("Title") > 0 AND length("InterestTerms") > 0),
            CHECK (("PublishedBy" IS NULL AND "PublishedAtUtc" IS NULL) OR
                   ("PublishedBy" IS NOT NULL AND "PublishedAtUtc" IS NOT NULL))
        );
        CREATE UNIQUE INDEX ix_bank_plan_one_pending_version ON central_bank_plan_drafts ("PlanId")
            WHERE "PublishedAtUtc" IS NULL;
        CREATE INDEX ix_bank_plan_draft_scope ON central_bank_plan_drafts ("PartnerId","BankId","CreatedAtUtc");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM central_bank_plan_drafts) OR EXISTS (SELECT 1 FROM central_bank_plan_authoring_grants) THEN
            RAISE EXCEPTION 'Cannot remove bank plan authoring history';
          END IF;
        END $$;
        DROP TABLE central_bank_plan_drafts;
        DROP TABLE central_bank_plan_authoring_grants;
        """);
}
