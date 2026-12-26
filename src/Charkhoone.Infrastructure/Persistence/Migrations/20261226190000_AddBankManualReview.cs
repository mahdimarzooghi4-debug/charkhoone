using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261226190000_AddBankManualReview")]
public sealed class AddBankManualReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
      CREATE TABLE central_bank_manual_review_grants (
        "NominationId" uuid PRIMARY KEY REFERENCES central_bank_manager_nominations("Id") ON DELETE RESTRICT,
        "Subject" character varying(256) NOT NULL,
        "BankId" character varying(128) NOT NULL,
        "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
        "AuthorizedAtUtc" timestamptz NOT NULL,
        "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
        "RevokedAtUtc" timestamptz,
        CHECK (length("Subject")>0 AND length("BankId")>0),
        CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL))
      );
      CREATE TABLE bank_manual_review_decisions (
        "ApprovalId" uuid PRIMARY KEY REFERENCES bank_approvals("Id") ON DELETE RESTRICT,
        "ApplicationId" uuid NOT NULL UNIQUE REFERENCES credit_applications("Id") ON DELETE RESTRICT,
        "NominationId" uuid NOT NULL REFERENCES central_bank_manual_review_grants("NominationId") ON DELETE RESTRICT,
        "BankId" character varying(128) NOT NULL,
        "PlanId" uuid NOT NULL,
        "PlanVersion" character varying(64) NOT NULL,
        "ConsentRevision" character varying(64) NOT NULL CHECK ("ConsentRevision" ~ '^[0-9a-f]{64}$'),
        "MaximumEligibleLoanRial" numeric NOT NULL CHECK ("MaximumEligibleLoanRial" > 0 AND "MaximumEligibleLoanRial"=trunc("MaximumEligibleLoanRial")),
        "Decision" text NOT NULL CHECK ("Decision" IN ('Approved','Declined')),
        "ApprovedLoanRial" numeric,
        "DecisionReference" character varying(200) NOT NULL CHECK(length(btrim("DecisionReference"))>0),
        "DecidedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
        "DecidedAtUtc" timestamptz NOT NULL,
        UNIQUE("BankId","DecisionReference"),
        CHECK (("Decision"='Approved' AND "ApprovedLoanRial" IS NOT NULL AND "ApprovedLoanRial">0 AND
                "ApprovedLoanRial"=trunc("ApprovedLoanRial") AND "ApprovedLoanRial"<="MaximumEligibleLoanRial")
             OR ("Decision"='Declined' AND "ApprovedLoanRial" IS NULL))
      );
      """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
      DO $$ BEGIN
        IF EXISTS(SELECT 1 FROM bank_manual_review_decisions) OR EXISTS(SELECT 1 FROM central_bank_manual_review_grants) THEN
          RAISE EXCEPTION 'Cannot remove bank decision or grant history';
        END IF;
      END $$;
      DROP TABLE bank_manual_review_decisions;
      DROP TABLE central_bank_manual_review_grants;
      """);
}
