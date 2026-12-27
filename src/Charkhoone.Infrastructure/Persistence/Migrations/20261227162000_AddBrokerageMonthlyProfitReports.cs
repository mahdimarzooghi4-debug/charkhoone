using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227162000_AddBrokerageMonthlyProfitReports")]
public sealed class AddBrokerageMonthlyProfitReports : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE public.brokerage_monthly_profit_reports (
            "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
            "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
            "PersianYear" integer NOT NULL CHECK ("PersianYear" BETWEEN 1300 AND 1600),
            "PersianMonth" integer NOT NULL CHECK ("PersianMonth" BETWEEN 1 AND 12),
            "ProfitRial" numeric NOT NULL CHECK ("ProfitRial"::text NOT IN ('NaN','Infinity','-Infinity') AND "ProfitRial"=trunc("ProfitRial") AND abs("ProfitRial")<100000000000000000000),
            "ReportedRatePercent" numeric NULL CHECK ("ReportedRatePercent" IS NULL OR ("ReportedRatePercent"::text NOT IN ('NaN','Infinity','-Infinity') AND abs("ReportedRatePercent")<=10000 AND "ReportedRatePercent"=trunc("ReportedRatePercent",4))),
            "BankInRial" numeric NOT NULL CHECK ("BankInRial">=0 AND "BankInRial"=trunc("BankInRial")),
            "SettlementInRial" numeric NOT NULL CHECK ("SettlementInRial">=0 AND "SettlementInRial"=trunc("SettlementInRial")),
            "RecordedReturnRial" numeric NOT NULL CHECK ("RecordedReturnRial">=0 AND "RecordedReturnRial"=trunc("RecordedReturnRial")),
            "ResourceEvidenceCount" bigint NOT NULL CHECK ("ResourceEvidenceCount">0),
            "ResourceFingerprint" varchar(64) NOT NULL CHECK ("ResourceFingerprint" ~ '^[0-9a-f]{64}$'),
            "PeriodEndUtc" timestamptz NOT NULL,
            "ReportedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "ReportedAtUtc" timestamptz NOT NULL CHECK ("ReportedAtUtc">="PeriodEndUtc"),
            UNIQUE("BrokerageId","PersianYear","PersianMonth"),
            UNIQUE("Id","BrokerageId"),
            CHECK("BankInRial"+"SettlementInRial">0)
        );
        CREATE TABLE public.brokerage_monthly_profit_payment_requests (
            "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
            "ReportId" uuid NOT NULL UNIQUE,
            "BrokerageId" uuid NOT NULL,
            "RequestedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RequestedAtUtc" timestamptz NOT NULL,
            FOREIGN KEY("ReportId","BrokerageId") REFERENCES public.brokerage_monthly_profit_reports("Id","BrokerageId") ON DELETE RESTRICT
        );
        -- This is a read projection of the canonical payment evidence, not a second
        -- ledger or a source of funds/payment authority. No provider credentials or
        -- private account identifiers are exposed through either scoped view.
        CREATE VIEW public.brokerage_confirmed_approved_payment_evidence WITH (security_barrier=true) AS
        SELECT c."InstructionId",c."ContractId",c."Purpose",c."SourceKind",c."SourcePartyId",
               c."DestinationKind",c."DestinationPartyId",c."AmountRial",c."FinalizedAtUtc" AS "ConfirmedAtUtc"
        FROM public.approved_payment_execution_claims c
        JOIN public.external_transactions e ON e."Id"=c."ExternalTransactionId"
        JOIN public.journal_entries j ON j."Id"=c."JournalEntryId"
        JOIN public.outbox_messages o ON o."Id"=c."OutboxMessageId"
        JOIN LATERAL (
          SELECT count(*) AS lines,count(DISTINCT l."LedgerAccountId") AS accounts,
                 count(*) FILTER(WHERE a."Currency"='IRR') AS irrlines,
                 COALESCE(sum(l."DebitRial"),0) AS debit,COALESCE(sum(l."CreditRial"),0) AS credit
          FROM public.journal_lines l JOIN public.ledger_accounts a ON a."Id"=l."LedgerAccountId"
          WHERE l."JournalEntryId"=j."Id"
        ) t ON true
        WHERE c."FinalizedOutcome"='Reconciled' AND c."Currency"='IRR' AND c."Mode" IN ('AuthorizedTransfer','GatewayCollection')
          AND e."Status"='Succeeded' AND e."AggregateType"='ApprovedPaymentIntent' AND e."OperationType"='approved_payment_execution'
          AND e."AggregateId"=c."InstructionId" AND e."Provider"=c."Provider" AND e."Currency"=c."Currency" AND e."AmountRial"=c."AmountRial"
          AND e."ExternalReference" IS NOT NULL AND btrim(e."ExternalReference")<>''
          AND NOT EXISTS(SELECT 1 FROM public.external_transactions duplicate WHERE duplicate."Id"<>e."Id"
            AND duplicate."Provider"=e."Provider" AND duplicate."ExternalReference"=e."ExternalReference" AND duplicate."Status"='Succeeded')
          AND e."IdempotencyKey"='ck-payment-v1-'||encode(sha256(convert_to(c."InstructionId"::text,'UTF8')),'hex')
          AND j."IdempotencyKey"=e."IdempotencyKey"||':journal'
          AND j."ReferenceType"='ApprovedPaymentIntent' AND j."ReferenceId"=c."InstructionId"
          AND j."ReversalOfJournalEntryId" IS NULL AND NOT EXISTS(SELECT 1 FROM public.journal_entries r WHERE r."ReversalOfJournalEntryId"=j."Id")
          AND t.lines>=2 AND t.accounts>=2 AND t.irrlines=t.lines AND t.debit=c."AmountRial" AND t.credit=c."AmountRial"
          AND o."Type"='approved-payment.reconciled.v1'
          AND o."PayloadJson" @> jsonb_build_object('instructionId',c."InstructionId",'contractId',c."ContractId",
            'externalTransactionId',e."Id",'purpose',c."Purpose",'amountRial',c."AmountRial",'currency',c."Currency",
            'sourceKind',c."SourceKind",'sourcePartyId',c."SourcePartyId",'destinationKind',c."DestinationKind",
            'destinationPartyId',c."DestinationPartyId",'journalEntryId',j."Id");
        CREATE VIEW public.brokerage_confirmed_resource_movements WITH (security_barrier=true) AS
        SELECT b."BrokerageId",p."InstructionId",p."ContractId",l."CreditApplicationId" AS "CaseId",p."Purpose",
               p."SourceKind",p."DestinationKind",p."AmountRial",p."ConfirmedAtUtc"
        FROM public.brokerage_confirmed_approved_payment_evidence p
        JOIN public.lease_contracts l ON l."Id"=p."ContractId"
        JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=l."CreditApplicationId"
        WHERE (p."Purpose"='BankFunding' AND p."SourceKind"='Bank' AND p."SourcePartyId"=b."BankPartnerId" AND p."DestinationKind"='Brokerage' AND p."DestinationPartyId"=b."BrokerageId")
           OR (p."Purpose"='BrokeragePlacement' AND p."SourceKind"='CharKhooneSettlement' AND p."DestinationKind"='Brokerage' AND p."DestinationPartyId"=b."BrokerageId")
           OR (p."Purpose"='BrokerageReturn' AND p."SourceKind"='Brokerage' AND p."SourcePartyId"=b."BrokerageId" AND p."DestinationKind"='CharKhooneSettlement');
        CREATE VIEW public.brokerage_confirmed_profit_receipts WITH (security_barrier=true) AS
        SELECT r."BrokerageId",r."Id" AS "ReportId",p."AmountRial",p."ConfirmedAtUtc"
        FROM public.brokerage_monthly_profit_reports r
        JOIN public.brokerage_monthly_profit_payment_requests q ON q."ReportId"=r."Id" AND q."BrokerageId"=r."BrokerageId"
        JOIN public.brokerage_confirmed_approved_payment_evidence p ON p."InstructionId"=q."Id"
        WHERE p."Purpose"='BrokerageMonthlyProfitReturn' AND p."ContractId" IS NULL
          AND p."SourceKind"='Brokerage' AND p."SourcePartyId"=r."BrokerageId" AND p."DestinationKind"='CharKhooneSettlement'
          AND p."AmountRial"=r."ProfitRial" AND p."ConfirmedAtUtc">=q."RequestedAtUtc";
        CREATE FUNCTION public.guard_brokerage_monthly_profit_record() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $guard$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable brokerage reporting record' USING ERRCODE='23514'; END IF;
          IF TG_TABLE_NAME='brokerage_monthly_profit_reports' THEN
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_partners b JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
               WHERE b."Id"=NEW."BrokerageId" AND b."IsActive" AND s."UserId"=NEW."ReportedBy" AND s."Role"='manager' AND s."IsActive")
            THEN RAISE EXCEPTION 'Report actor outside current brokerage scope' USING ERRCODE='23514'; END IF;
          ELSE
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_monthly_profit_reports r JOIN public.brokerage_partners b ON b."Id"=r."BrokerageId"
               JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
               WHERE r."Id"=NEW."ReportId" AND r."BrokerageId"=NEW."BrokerageId" AND r."ProfitRial">0
                 AND NEW."RequestedAtUtc">=r."ReportedAtUtc" AND b."IsActive" AND s."UserId"=NEW."RequestedBy" AND s."Role"='manager' AND s."IsActive")
            THEN RAISE EXCEPTION 'Payment request outside current report scope' USING ERRCODE='23514'; END IF;
          END IF;
          RETURN NEW;
        END; $guard$;
        CREATE TRIGGER brokerage_profit_report_guard BEFORE INSERT OR UPDATE OR DELETE ON public.brokerage_monthly_profit_reports
            FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_monthly_profit_record();
        CREATE TRIGGER brokerage_profit_request_guard BEFORE INSERT OR UPDATE OR DELETE ON public.brokerage_monthly_profit_payment_requests
            FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_monthly_profit_record();
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.brokerage_monthly_profit_reports) OR EXISTS(SELECT 1 FROM public.brokerage_monthly_profit_payment_requests)
          THEN RAISE EXCEPTION 'Cannot remove brokerage reporting history'; END IF; END $$;
        DROP VIEW public.brokerage_confirmed_profit_receipts;
        DROP VIEW public.brokerage_confirmed_resource_movements;
        DROP VIEW public.brokerage_confirmed_approved_payment_evidence;
        DROP TABLE public.brokerage_monthly_profit_payment_requests;
        DROP TABLE public.brokerage_monthly_profit_reports;
        DROP FUNCTION public.guard_brokerage_monthly_profit_record();
        """);
}
