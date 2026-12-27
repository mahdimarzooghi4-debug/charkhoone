using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227123000_AddBankManualReviewCorrelation")]
public sealed class AddBankManualReviewCorrelation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
      CREATE TABLE bank_manual_review_key_guard (
        "Singleton" boolean PRIMARY KEY CHECK ("Singleton"),
        "Fingerprint" character varying(64) NOT NULL CHECK ("Fingerprint" ~ '^[0-9a-f]{64}$')
      );
      CREATE TABLE bank_manual_review_references (
        "Reference" character varying(37) PRIMARY KEY CHECK ("Reference" ~ '^CKMR-[0-9a-f]{32}$'),
        "ApprovalId" uuid NOT NULL REFERENCES bank_approvals("Id") ON DELETE RESTRICT,
        "ApplicationId" uuid NOT NULL REFERENCES credit_applications("Id") ON DELETE RESTRICT,
        "ApplicantId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
        "NominationId" uuid NOT NULL REFERENCES central_bank_manual_review_grants("NominationId") ON DELETE RESTRICT,
        "ManagerId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
        "BankId" character varying(128) NOT NULL,
        "PlanRowId" uuid NOT NULL REFERENCES bank_loan_plan_versions("Id") ON DELETE RESTRICT,
        "PlanId" uuid NOT NULL,
        "PlanVersion" character varying(64) NOT NULL,
        "ConsentRevision" character varying(64) NOT NULL CHECK ("ConsentRevision" ~ '^[0-9a-f]{64}$'),
        "MaximumEligibleLoanRial" numeric NOT NULL CHECK ("MaximumEligibleLoanRial">0 AND "MaximumEligibleLoanRial"=trunc("MaximumEligibleLoanRial")),
        "Grade" character varying(16) NOT NULL,
        "Generation" integer NOT NULL CHECK ("Generation">0),
        "IssuedAtUtc" timestamptz NOT NULL,
        "ExpiresAtUtc" timestamptz NOT NULL,
        "ScopeDigest" character varying(64) NOT NULL CHECK ("ScopeDigest" ~ '^[0-9a-f]{64}$'),
        "Signature" character varying(64) NOT NULL CHECK ("Signature" ~ '^[0-9a-f]{64}$'),
        UNIQUE ("ApprovalId","Generation"),
        CHECK ("ExpiresAtUtc" > "IssuedAtUtc")
      );
      ALTER TABLE bank_manual_review_decisions ADD COLUMN "CorrelationReference" character varying(37)
        REFERENCES bank_manual_review_references("Reference") ON DELETE RESTRICT;
      ALTER TABLE bank_manual_review_decisions ADD COLUMN "DecisionSignature" character varying(64);
      ALTER TABLE bank_manual_review_decisions ADD CONSTRAINT ck_bank_manual_decision_reference
        CHECK (("CorrelationReference" IS NULL AND "DecisionSignature" IS NULL) OR
          ("CorrelationReference" IS NOT NULL AND "CorrelationReference"="DecisionReference" AND "DecisionSignature" IS NOT NULL AND "DecisionSignature" ~ '^[0-9a-f]{64}$'));
      """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
      DO $$ BEGIN
        IF EXISTS(SELECT 1 FROM bank_manual_review_references) THEN
          RAISE EXCEPTION 'Cannot remove issued bank review reference history';
        END IF;
      END $$;
      ALTER TABLE bank_manual_review_decisions DROP CONSTRAINT ck_bank_manual_decision_reference;
      ALTER TABLE bank_manual_review_decisions DROP COLUMN "DecisionSignature";
      ALTER TABLE bank_manual_review_decisions DROP COLUMN "CorrelationReference";
      DROP TABLE bank_manual_review_references;
      DROP TABLE bank_manual_review_key_guard;
      """);
}
