using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218110000_AddManualPaymentEvidence")]
public sealed class AddManualPaymentEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE manual_payment_evidence (
            "Id" uuid PRIMARY KEY,
            "ActorSubject" varchar(200) NOT NULL,
            "PaymentType" text NOT NULL CHECK ("PaymentType" IN ('tenant','owner','partner')),
            "CaseId" uuid REFERENCES credit_applications("Id") ON DELETE RESTRICT,
            "PartnerBankId" uuid REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "PartnerOrganizationId" uuid REFERENCES central_organization_directory("Id") ON DELETE RESTRICT,
            "PartnerBrokerageId" uuid REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "IssuerBankId" uuid NOT NULL REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "BankReference" varchar(120) NOT NULL CHECK (length(btrim("BankReference")) > 0),
            "AmountRial" numeric(24,4) NOT NULL CHECK ("AmountRial" > 0),
            "PaidAtUtc" timestamptz NOT NULL,
            "Method" text NOT NULL CHECK ("Method" IN ('transfer','paya','satna','cash')),
            "Reason" varchar(1000) NOT NULL CHECK (length(btrim("Reason")) > 0),
            "ReceiptMime" text NOT NULL CHECK ("ReceiptMime" IN ('application/pdf','image/png','image/jpeg')),
            "Receipt" bytea NOT NULL CHECK (octet_length("Receipt") BETWEEN 1 AND 2097152),
            "ReceiptSha256" varchar(64) NOT NULL CHECK (length("ReceiptSha256") = 64),
            "PayloadHash" varchar(64) NOT NULL CHECK (length("PayloadHash") = 64),
            "Status" text NOT NULL DEFAULT 'PendingReconciliation' CHECK ("Status" = 'PendingReconciliation'),
            "CreatedAtUtc" timestamptz NOT NULL,
            CHECK (num_nonnulls("CaseId","PartnerBankId","PartnerOrganizationId","PartnerBrokerageId") = 1),
            CHECK (("PaymentType" = 'partner') = ("CaseId" IS NULL)),
            UNIQUE ("IssuerBankId", "BankReference")
        );
        CREATE INDEX ix_manual_payment_evidence_created ON manual_payment_evidence ("CreatedAtUtc", "Id");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM manual_payment_evidence) THEN
                RAISE EXCEPTION 'Cannot remove financial evidence';
            END IF;
        END $$;
        DROP TABLE manual_payment_evidence;
        """);
}
