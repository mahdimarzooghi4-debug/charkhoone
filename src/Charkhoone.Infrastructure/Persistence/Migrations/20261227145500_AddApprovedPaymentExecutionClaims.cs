using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227145500_AddApprovedPaymentExecutionClaims")]
public sealed class AddApprovedPaymentExecutionClaims : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE public.approved_payment_execution_claims (
            "InstructionId" uuid PRIMARY KEY,
            "ExternalTransactionId" uuid NOT NULL UNIQUE REFERENCES public.external_transactions("Id") ON DELETE RESTRICT,
            "ApprovalId" uuid NOT NULL,
            "ContractId" uuid NULL REFERENCES public.lease_contracts("Id") ON DELETE RESTRICT,
            "Purpose" varchar(40) NOT NULL,
            "SourceKind" varchar(40) NOT NULL,
            "SourcePartyId" uuid NOT NULL,
            "SourceAccountBindingId" uuid NOT NULL,
            "DestinationKind" varchar(40) NOT NULL,
            "DestinationPartyId" uuid NOT NULL,
            "DestinationAccountBindingId" uuid NOT NULL,
            "AmountRial" numeric NOT NULL,
            "Currency" varchar(8) NOT NULL,
            "Provider" varchar(128) NOT NULL,
            "Mode" varchar(40) NOT NULL,
            "CreatedAtUtc" timestamptz NOT NULL,
            "FinalizedOutcome" varchar(32) NULL,
            "JournalEntryId" uuid NULL UNIQUE REFERENCES public.journal_entries("Id") ON DELETE RESTRICT,
            "OutboxMessageId" uuid NULL UNIQUE REFERENCES public.outbox_messages("Id") ON DELETE RESTRICT,
            "FinalizedAtUtc" timestamptz NULL,
            CONSTRAINT ck_approved_payment_claim_identity CHECK (
                "InstructionId" <> '00000000-0000-0000-0000-000000000000' AND
                "ApprovalId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourcePartyId" <> '00000000-0000-0000-0000-000000000000' AND
                "DestinationPartyId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourceAccountBindingId" <> '00000000-0000-0000-0000-000000000000' AND
                "DestinationAccountBindingId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourceAccountBindingId" <> "DestinationAccountBindingId" AND
                ("Purpose" = 'MembershipFee' OR "ContractId" IS NOT NULL)),
            CONSTRAINT ck_approved_payment_claim_money CHECK (
                "AmountRial" > 0 AND "AmountRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "AmountRial" = trunc("AmountRial") AND "Currency" = 'IRR' AND
                btrim("Provider") <> '' AND lower("Provider") NOT IN ('unavailable','development-mock')),
            CONSTRAINT ck_approved_payment_claim_route CHECK (
                ("Purpose","SourceKind","DestinationKind","Mode") IN (
                    ('TenantContribution','Tenant','CharKhooneSettlement','GatewayCollection'),
                    ('TenantMonthly','Tenant','CharKhooneSettlement','GatewayCollection'),
                    ('OrganizationShare','Organization','CharKhooneSettlement','GatewayCollection'),
                    ('BankFunding','Bank','Brokerage','AuthorizedTransfer'),
                    ('OwnerPayout','CharKhooneSettlement','Owner','AuthorizedTransfer'),
                    ('BankRemittance','CharKhooneSettlement','Bank','AuthorizedTransfer'),
                    ('BrokeragePlacement','CharKhooneSettlement','Brokerage','AuthorizedTransfer'),
                    ('BrokerageReturn','Brokerage','CharKhooneSettlement','AuthorizedTransfer'),
                    ('MembershipFee','Tenant','CharKhooneRevenue','GatewayCollection'))),
            CONSTRAINT ck_approved_payment_claim_terminal CHECK (
                ( "FinalizedOutcome" IS NULL AND num_nonnulls("JournalEntryId","OutboxMessageId","FinalizedAtUtc") = 0 )
                OR ("FinalizedOutcome" IS NOT NULL AND "FinalizedOutcome" = 'Reconciled'
                    AND num_nonnulls("JournalEntryId","OutboxMessageId","FinalizedAtUtc") = 3 AND "FinalizedAtUtc" >= "CreatedAtUtc")
                OR ("FinalizedOutcome" IS NOT NULL AND "FinalizedOutcome" = 'Failed'
                    AND "JournalEntryId" IS NULL AND num_nonnulls("OutboxMessageId","FinalizedAtUtc") = 2 AND "FinalizedAtUtc" >= "CreatedAtUtc"))
        );
        -- No new grants to runtime/provider roles; rollout must explicitly review
        -- role grants alongside the trusted authority/finalizer/provider.
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.approved_payment_execution_claims)
          THEN RAISE EXCEPTION 'Cannot remove approved payment execution claim history'; END IF; END $$;
        DROP TABLE public.approved_payment_execution_claims;
        """);
}
