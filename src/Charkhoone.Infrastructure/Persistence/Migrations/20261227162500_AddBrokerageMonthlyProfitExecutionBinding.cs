using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227162500_AddBrokerageMonthlyProfitExecutionBinding")]
public sealed class AddBrokerageMonthlyProfitExecutionBinding : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        -- Distinct aggregate return; never reinterpret an existing per-contract
        -- BrokerageReturn and never attach a synthetic contract.
        ALTER TABLE public.approved_payment_execution_claims
          DROP CONSTRAINT ck_approved_payment_claim_identity,
          DROP CONSTRAINT ck_approved_payment_claim_route;
        ALTER TABLE public.approved_payment_execution_claims
          ADD CONSTRAINT ck_approved_payment_claim_identity CHECK (
                "InstructionId" <> '00000000-0000-0000-0000-000000000000' AND
                "ApprovalId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourcePartyId" <> '00000000-0000-0000-0000-000000000000' AND
                "DestinationPartyId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourceAccountBindingId" <> '00000000-0000-0000-0000-000000000000' AND
                "DestinationAccountBindingId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourceAccountBindingId" <> "DestinationAccountBindingId" AND
                (("Purpose" = 'BrokerageMonthlyProfitReturn' AND "ContractId" IS NULL AND "ApprovalId" <> "InstructionId") OR
                 ("Purpose" <> 'BrokerageMonthlyProfitReturn' AND ("Purpose" = 'MembershipFee' OR "ContractId" IS NOT NULL)))),
          ADD CONSTRAINT ck_approved_payment_claim_route CHECK (
                ("Purpose" = 'TenantContribution' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'TenantMonthly' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'OrganizationShare' AND "SourceKind" = 'Organization' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'BankFunding' AND "SourceKind" = 'Bank' AND "DestinationKind" = 'Brokerage' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'OwnerPayout' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Owner' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BankRemittance' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Bank' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BrokeragePlacement' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Brokerage' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose"::text = ANY (ARRAY['BrokerageReturn'::text,'BrokerageMonthlyProfitReturn'::text]) AND "SourceKind" = 'Brokerage' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'MembershipFee' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneRevenue' AND "Mode" = 'GatewayCollection'));

        -- The immutable canonical execution instruction is the semantic request
        -- id, not a new caller-supplied payment id. Other purposes stay unrelated.
        ALTER TABLE public.approved_payment_execution_claims
          ADD COLUMN "BrokerageProfitPaymentRequestId" uuid GENERATED ALWAYS AS
            (CASE WHEN "Purpose" = 'BrokerageMonthlyProfitReturn' THEN "InstructionId" ELSE NULL END) STORED,
          ADD CONSTRAINT fk_approved_payment_claim_profit_request
            FOREIGN KEY ("BrokerageProfitPaymentRequestId")
            REFERENCES public.brokerage_monthly_profit_payment_requests("Id") ON DELETE RESTRICT;

        -- Exact, current historical evidence at the report's immutable cutoff.
        -- The same algorithm is used at report/request creation. This proves an
        -- unchanged source movement snapshot, not available spendable cash.
        CREATE VIEW public.brokerage_current_profit_resource_snapshots WITH (security_barrier=true) AS
        SELECT p."Id" AS "ReportId",p."BrokerageId"
        FROM public.brokerage_monthly_profit_reports p
        JOIN LATERAL (
          SELECT COALESCE(sum(m."AmountRial") FILTER(WHERE m."Purpose"='BankFunding'),0) AS bank_in,
            COALESCE(sum(m."AmountRial") FILTER(WHERE m."Purpose"='BrokeragePlacement'),0) AS settlement_in,
            COALESCE(sum(m."AmountRial") FILTER(WHERE m."Purpose"='BrokerageReturn'),0) AS recorded_return,
            count(*) AS evidence_count,
            encode(sha256(convert_to(COALESCE(string_agg(m."InstructionId"::text||':'||m."Purpose"||':'||trunc(m."AmountRial")::text||':'||m."ContractId"::text,'|' ORDER BY m."InstructionId"),''),'UTF8')),'hex') AS fingerprint
          FROM public.brokerage_confirmed_resource_movements m
          WHERE m."BrokerageId"=p."BrokerageId" AND m."ConfirmedAtUtc"<p."PeriodEndUtc"
        ) t ON true
        WHERE t.evidence_count>0 AND t.bank_in+t.settlement_in>0
          AND t.evidence_count=p."ResourceEvidenceCount" AND t.fingerprint=p."ResourceFingerprint"
          AND t.bank_in=p."BankInRial" AND t.settlement_in=p."SettlementInRial" AND t.recorded_return=p."RecordedReturnRial";

        -- Independently defend confirmed approved provider reference uniqueness.
        -- Legacy operations are not modified or reinterpreted. A conflicting
        -- candidate migration fails closed rather than deleting existing history.
        CREATE UNIQUE INDEX uq_approved_execution_confirmed_provider_reference
          ON public.external_transactions("Provider","ExternalReference")
          WHERE "AggregateType"='ApprovedPaymentIntent' AND "OperationType"='approved_payment_execution'
            AND "Status"='Succeeded' AND "ExternalReference" IS NOT NULL;

        CREATE FUNCTION public.guard_approved_brokerage_monthly_profit_claim() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog, public AS $profit_claim_guard$
        BEGIN
          IF NEW."Purpose" = 'BrokerageMonthlyProfitReturn' THEN
            -- The trusted approval remains separate from the report/request. The
            -- route authority must still establish valid provider ownership,
            -- mandate, genuinely available profit and no legacy overlap. This
            -- trigger only proves exact immutable canonical facts, not authority.
            IF NEW."ContractId" IS NOT NULL OR NOT EXISTS (
              SELECT 1 FROM public.brokerage_monthly_profit_payment_requests q
              JOIN public.brokerage_monthly_profit_reports p ON p."Id"=q."ReportId" AND p."BrokerageId"=q."BrokerageId"
              WHERE q."Id"=NEW."InstructionId" AND q."BrokerageId"=NEW."SourcePartyId"
                AND p."ProfitRial"=NEW."AmountRial" AND NEW."ApprovalId"<>q."Id" AND NEW."ApprovalId"<>p."Id"
                AND EXISTS(SELECT 1 FROM public.brokerage_current_profit_resource_snapshots current_resources
                    WHERE current_resources."ReportId"=p."Id" AND current_resources."BrokerageId"=p."BrokerageId")
            ) THEN RAISE EXCEPTION 'Invalid exact brokerage monthly profit request' USING ERRCODE='23514'; END IF;
          ELSIF EXISTS (SELECT 1 FROM public.brokerage_monthly_profit_payment_requests q WHERE q."Id"=NEW."InstructionId") THEN
            RAISE EXCEPTION 'Brokerage monthly profit request cannot execute as another purpose' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $profit_claim_guard$;
        CREATE TRIGGER approved_brokerage_monthly_profit_claim_guard BEFORE INSERT
          ON public.approved_payment_execution_claims FOR EACH ROW
          EXECUTE FUNCTION public.guard_approved_brokerage_monthly_profit_claim();
        -- No new grants, provider, worker, execution authorization or ledger writes.
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.approved_payment_execution_claims WHERE "Purpose"='BrokerageMonthlyProfitReturn')
          THEN RAISE EXCEPTION 'Cannot remove brokerage monthly profit execution history'; END IF; END $$;
        DROP TRIGGER approved_brokerage_monthly_profit_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_approved_brokerage_monthly_profit_claim();
        DROP VIEW public.brokerage_current_profit_resource_snapshots;
        DROP INDEX public.uq_approved_execution_confirmed_provider_reference;
        ALTER TABLE public.approved_payment_execution_claims
          DROP CONSTRAINT fk_approved_payment_claim_profit_request,
          DROP COLUMN "BrokerageProfitPaymentRequestId",
          DROP CONSTRAINT ck_approved_payment_claim_identity,
          DROP CONSTRAINT ck_approved_payment_claim_route;
        ALTER TABLE public.approved_payment_execution_claims
          ADD CONSTRAINT ck_approved_payment_claim_identity CHECK (
                "InstructionId" <> '00000000-0000-0000-0000-000000000000' AND
                "ApprovalId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourcePartyId" <> '00000000-0000-0000-0000-000000000000' AND
                "DestinationPartyId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourceAccountBindingId" <> '00000000-0000-0000-0000-000000000000' AND
                "DestinationAccountBindingId" <> '00000000-0000-0000-0000-000000000000' AND
                "SourceAccountBindingId" <> "DestinationAccountBindingId" AND
                ("Purpose" = 'MembershipFee' OR "ContractId" IS NOT NULL)),
          ADD CONSTRAINT ck_approved_payment_claim_route CHECK (
                ("Purpose" = 'TenantContribution' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'TenantMonthly' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'OrganizationShare' AND "SourceKind" = 'Organization' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'BankFunding' AND "SourceKind" = 'Bank' AND "DestinationKind" = 'Brokerage' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'OwnerPayout' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Owner' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BankRemittance' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Bank' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BrokeragePlacement' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Brokerage' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BrokerageReturn' AND "SourceKind" = 'Brokerage' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'MembershipFee' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneRevenue' AND "Mode" = 'GatewayCollection'));
        """);
}
