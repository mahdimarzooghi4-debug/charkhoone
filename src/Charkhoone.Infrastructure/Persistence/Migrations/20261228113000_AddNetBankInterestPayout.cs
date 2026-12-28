using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261228113000_AddNetBankInterestPayout")]
public sealed class AddNetBankInterestPayout:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE OR REPLACE VIEW public.structured_monthly_payout_read WITH (security_barrier=true) AS
          SELECT h."ContractId",l."Status" AS "ContractStatus",m."ContractMonthNumber",m."DueAtUtc",
            p.purpose AS "Purpose",p.party AS "PayeePartyId",p.amount AS "AmountRial",
            q."Id" AS "RequestId",q."RequestedAtUtc",e."AmountRial" AS "PaidRial",e."ConfirmedAtUtc"
          FROM public.structured_contract_payer_terms h
          JOIN public.structured_collection_fenced_contracts f ON f."ContractId"=h."ContractId"
          JOIN public.lease_contracts l ON l."Id"=h."ContractId" AND l."TenantUserId"=h."ApplicantUserId"
              AND l."CreditApplicationId"=h."ApplicationId" AND l."BankLoanPlanId"=h."PlanId" AND l."BankLoanPlanVersion"=h."PlanVersion"
          JOIN public.lease_contract_terms t ON t."ContractId"=h."ContractId" AND t."SourceReference"=h."SourceReference" AND t."CapturedAtUtc"=h."CapturedAtUtc"
          JOIN public.structured_contract_payer_months m ON m."ContractId"=h."ContractId"
          JOIN public.lease_contract_schedule_months s ON s."ContractId"=m."ContractId" AND s."ContractMonthNumber"=m."ContractMonthNumber" AND s."DueAtUtc"=m."DueAtUtc"
          LEFT JOIN public.bank_plan_revenue_agreement_bindings rb ON rb."PlanVersionId"=h."PlanVersionId"
          LEFT JOIN public.partner_revenue_agreements ra ON ra."Id"=rb."AgreementId" AND ra."BankDirectoryId"=h."BankPartnerId"
               AND ra."BrokerageId" IS NULL AND rb."BankPartnerId"=h."BankPartnerId"
               AND (s."DueAtUtc" AT TIME ZONE 'Asia/Tehran')::date>=ra."StartsOn"
               AND (ra."EndsOn" IS NULL OR (s."DueAtUtc" AT TIME ZONE 'Asia/Tehran')::date<=ra."EndsOn")
          CROSS JOIN LATERAL (VALUES ('OwnerPayout'::text,l."OwnerUserId",s."OwnerPaymentRial"),
              ('BankRemittance'::text,h."BankPartnerId",CASE WHEN rb."PlanVersionId" IS NULL THEN s."BankInterestRial"
                  WHEN ra."Id" IS NULL THEN 0::numeric ELSE s."BankInterestRial"-trunc(s."BankInterestRial"*ra."RatePercent"/100) END)) p(purpose,party,amount)
          LEFT JOIN public.structured_monthly_payout_requests q ON q."ContractId"=h."ContractId" AND q."ContractMonthNumber"=m."ContractMonthNumber"
              AND q."Purpose"=p.purpose AND q."PayeePartyId"=p.party AND q."AmountRial"=p.amount
          LEFT JOIN public.brokerage_confirmed_approved_payment_evidence e ON e."InstructionId"=q."Id" AND e."ContractId"=h."ContractId"
              AND e."Purpose"=p.purpose AND e."DestinationPartyId"=p.party AND e."AmountRial"=p.amount
              AND e."SourceKind"='CharKhooneSettlement' AND e."DestinationKind"=CASE WHEN p.purpose='OwnerPayout' THEN 'Owner' ELSE 'Bank' END
              AND e."ConfirmedAtUtc">=q."RequestedAtUtc"
              AND (p.purpose<>'BankRemittance' OR rb."PlanVersionId" IS NULL OR trunc(s."BankInterestRial"*ra."RatePercent"/100)=0 OR EXISTS(
                SELECT 1 FROM public.journal_entries j JOIN public.journal_lines jl ON jl."JournalEntryId"=j."Id"
                JOIN public.ledger_accounts ac ON ac."Id"=jl."LedgerAccountId"
                WHERE j."ReferenceType"='BankInterestRetention' AND j."ReferenceId"=q."Id" AND j."ReversalOfJournalEntryId" IS NULL
                AND NOT EXISTS(SELECT 1 FROM public.journal_entries rz WHERE rz."ReversalOfJournalEntryId"=j."Id")
                AND ac."Code"='platform-revenue-bank-fee' AND ac."ContractId" IS NULL AND ac."Currency"='IRR'
                AND jl."CreditRial"=trunc(s."BankInterestRial"*ra."RatePercent"/100) AND jl."DebitRial"=0));

        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.structured_monthly_payout_requests q
          JOIN public.structured_contract_payer_terms h ON h."ContractId"=q."ContractId"
          JOIN public.bank_plan_revenue_agreement_bindings b ON b."PlanVersionId"=h."PlanVersionId"
          WHERE q."Purpose"='BankRemittance') THEN RAISE EXCEPTION 'Cannot remove net bank interest payment history'; END IF; END $$;
        CREATE OR REPLACE VIEW public.structured_monthly_payout_read WITH (security_barrier=true) AS
          SELECT h."ContractId",l."Status" AS "ContractStatus",m."ContractMonthNumber",m."DueAtUtc",
            p.purpose AS "Purpose",p.party AS "PayeePartyId",p.amount AS "AmountRial",
            q."Id" AS "RequestId",q."RequestedAtUtc",e."AmountRial" AS "PaidRial",e."ConfirmedAtUtc"
          FROM public.structured_contract_payer_terms h
          JOIN public.structured_collection_fenced_contracts f ON f."ContractId"=h."ContractId"
          JOIN public.lease_contracts l ON l."Id"=h."ContractId" AND l."TenantUserId"=h."ApplicantUserId"
              AND l."CreditApplicationId"=h."ApplicationId" AND l."BankLoanPlanId"=h."PlanId" AND l."BankLoanPlanVersion"=h."PlanVersion"
          JOIN public.lease_contract_terms t ON t."ContractId"=h."ContractId" AND t."SourceReference"=h."SourceReference" AND t."CapturedAtUtc"=h."CapturedAtUtc"
          JOIN public.structured_contract_payer_months m ON m."ContractId"=h."ContractId"
          JOIN public.lease_contract_schedule_months s ON s."ContractId"=m."ContractId" AND s."ContractMonthNumber"=m."ContractMonthNumber" AND s."DueAtUtc"=m."DueAtUtc"
          CROSS JOIN LATERAL (VALUES ('OwnerPayout'::text,l."OwnerUserId",s."OwnerPaymentRial"),
              ('BankRemittance'::text,h."BankPartnerId",s."BankInterestRial")) p(purpose,party,amount)
          LEFT JOIN public.structured_monthly_payout_requests q ON q."ContractId"=h."ContractId" AND q."ContractMonthNumber"=m."ContractMonthNumber"
              AND q."Purpose"=p.purpose AND q."PayeePartyId"=p.party AND q."AmountRial"=p.amount
          LEFT JOIN public.brokerage_confirmed_approved_payment_evidence e ON e."InstructionId"=q."Id" AND e."ContractId"=h."ContractId"
              AND e."Purpose"=p.purpose AND e."DestinationPartyId"=p.party AND e."AmountRial"=p.amount
              AND e."SourceKind"='CharKhooneSettlement' AND e."DestinationKind"=CASE WHEN p.purpose='OwnerPayout' THEN 'Owner' ELSE 'Bank' END
              AND e."ConfirmedAtUtc">=q."RequestedAtUtc";

        """);
}
