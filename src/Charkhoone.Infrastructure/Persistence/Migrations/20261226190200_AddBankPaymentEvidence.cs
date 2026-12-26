using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261226190200_AddBankPaymentEvidence")]
public sealed class AddBankPaymentEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_bank_funding_evidence_grants (
            "NominationId" uuid PRIMARY KEY REFERENCES central_bank_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" varchar(256) NOT NULL CHECK (length("Subject") > 0),
            "BankId" varchar(128) NOT NULL CHECK (length("BankId") > 0),
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (("RevokedBy" IS NULL) = ("RevokedAtUtc" IS NULL))
        );
        -- Use the same immutable operator evidence queue and its existing
        -- globally unique issuer/reference constraint. This is a new evidence
        -- classification, not a financial instruction, transaction or payment status.
        DO $$ DECLARE previous_check text; BEGIN
            SELECT c.conname INTO STRICT previous_check
              FROM pg_constraint c
             WHERE c.conrelid = 'public.manual_payment_evidence'::regclass
               AND c.contype = 'c'
               AND c.conkey = ARRAY[(SELECT attnum FROM pg_attribute
                   WHERE attrelid = c.conrelid AND attname = 'PaymentType')]::smallint[];
            EXECUTE format('ALTER TABLE public.manual_payment_evidence DROP CONSTRAINT %I', previous_check);
        END $$;
        ALTER TABLE manual_payment_evidence
            ADD COLUMN "BankFundingAllocationId" uuid REFERENCES funding_allocations("Id") ON DELETE RESTRICT,
            ADD COLUMN "BankFundingFreezeId" uuid REFERENCES fund_principal_freezes("Id") ON DELETE RESTRICT,
            ADD CONSTRAINT ck_manual_payment_type_with_bank_funding
                CHECK ("PaymentType" IN ('tenant','owner','partner','bank-funding')),
            ADD CONSTRAINT ck_manual_bank_funding_target CHECK (
                ("PaymentType" = 'bank-funding' AND "CaseId" IS NOT NULL
                    AND "BankFundingAllocationId" IS NOT NULL AND "BankFundingFreezeId" IS NOT NULL
                    AND "AmountRial" = trunc("AmountRial"))
                OR ("PaymentType" <> 'bank-funding' AND "BankFundingAllocationId" IS NULL
                    AND "BankFundingFreezeId" IS NULL));
        CREATE UNIQUE INDEX ix_manual_bank_funding_allocation
            ON manual_payment_evidence ("BankFundingAllocationId") WHERE "BankFundingAllocationId" IS NOT NULL;
        CREATE UNIQUE INDEX ix_manual_bank_funding_freeze
            ON manual_payment_evidence ("BankFundingFreezeId") WHERE "BankFundingFreezeId" IS NOT NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM central_bank_funding_evidence_grants)
                OR EXISTS (SELECT 1 FROM manual_payment_evidence WHERE "PaymentType" = 'bank-funding') THEN
                RAISE EXCEPTION 'Cannot remove bank funding evidence or grant history';
            END IF;
        END $$;
        DROP INDEX ix_manual_bank_funding_allocation;
        DROP INDEX ix_manual_bank_funding_freeze;
        ALTER TABLE manual_payment_evidence
            DROP CONSTRAINT ck_manual_bank_funding_target,
            DROP CONSTRAINT ck_manual_payment_type_with_bank_funding,
            DROP COLUMN "BankFundingAllocationId",
            DROP COLUMN "BankFundingFreezeId",
            ADD CONSTRAINT ck_manual_payment_original_type CHECK ("PaymentType" IN ('tenant','owner','partner'));
        DROP TABLE central_bank_funding_evidence_grants;
        """);
}
