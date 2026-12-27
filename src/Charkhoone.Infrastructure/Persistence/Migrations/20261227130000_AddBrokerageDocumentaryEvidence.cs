using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227130000_AddBrokerageDocumentaryEvidence")]
public sealed class AddBrokerageDocumentaryEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE public.brokerage_documentary_grants (
            "Id" uuid PRIMARY KEY,
            "BrokerageId" uuid NOT NULL,
            "UserId" uuid NOT NULL,
            "Subject" varchar(200) NOT NULL CHECK (length(btrim("Subject"))>0),
            "MembershipUpdatedAtUtc" timestamptz NOT NULL,
            "IssuerBankId" uuid NOT NULL REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "CounterpartyBankId" uuid NOT NULL REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "Direction" text NOT NULL CHECK ("Direction" IN ('receive','pay')),
            "MaxAmountRial" numeric(24,4) NOT NULL CHECK ("MaxAmountRial">0),
            "AuthorizationReference" varchar(120) NOT NULL CHECK (length(btrim("AuthorizationReference"))>0),
            "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT CHECK ("AuthorizedBy"<>"UserId"),
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            FOREIGN KEY ("BrokerageId","UserId") REFERENCES brokerage_staff("BrokerageId","UserId") ON DELETE RESTRICT,
            CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL)),
            CHECK ("RevokedAtUtc" IS NULL OR "RevokedAtUtc">="AuthorizedAtUtc")
        );
        CREATE UNIQUE INDEX ix_brokerage_documentary_grants_active ON brokerage_documentary_grants
            ("BrokerageId","UserId","IssuerBankId","CounterpartyBankId","Direction") WHERE "RevokedAtUtc" IS NULL;
        CREATE TABLE public.brokerage_documentary_evidence (
            "EvidenceId" uuid PRIMARY KEY REFERENCES manual_payment_evidence("Id") ON DELETE RESTRICT,
            "GrantId" uuid NOT NULL REFERENCES brokerage_documentary_grants("Id") ON DELETE RESTRICT
        );
        CREATE INDEX ix_brokerage_documentary_evidence_grant ON brokerage_documentary_evidence ("GrantId");
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM public.brokerage_documentary_grants) OR EXISTS (SELECT 1 FROM public.brokerage_documentary_evidence) THEN
            RAISE EXCEPTION 'Cannot remove brokerage documentary evidence or its grant history';
          END IF;
        END $$;
        DROP TABLE public.brokerage_documentary_evidence;
        DROP TABLE public.brokerage_documentary_grants;
        """);
}
