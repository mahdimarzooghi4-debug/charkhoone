using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227147000_AddMonthlyPaymentLegPlanning")]
public sealed class AddMonthlyPaymentLegPlanning:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.monthly_payment_leg_plans (
            "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
            "ObligationId" uuid NOT NULL UNIQUE REFERENCES public.monthly_obligations("Id") ON DELETE RESTRICT,
            "ContractId" uuid NOT NULL REFERENCES public.lease_contracts("Id") ON DELETE RESTRICT,
            "ContractMonthNumber" integer NOT NULL CHECK ("ContractMonthNumber" BETWEEN 1 AND 12),
            "DueAtUtc" timestamptz NOT NULL,
            "PolicyVersion" varchar(64) NOT NULL CHECK ("PolicyVersion"='monthly-collection-only-v1'),
            "TermsFingerprint" varchar(64) NOT NULL CHECK ("TermsFingerprint" ~ '^[0-9a-f]{64}$'),
            "ApprovalId" uuid NOT NULL UNIQUE CHECK ("ApprovalId"<>'00000000-0000-0000-0000-000000000000'),
            "PlanVersionId" uuid NOT NULL,
            "RelationshipId" uuid NOT NULL,
            "BankPartnerId" uuid NOT NULL,
            "BrokerageId" uuid NOT NULL,
            "TenantPartyId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "OwnerPartyId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "SettlementPartyId" uuid NOT NULL CHECK ("SettlementPartyId"<>'00000000-0000-0000-0000-000000000000'),
            "OrganizationAcceptanceId" uuid NULL REFERENCES public.organization_plan_acceptances("Id") ON DELETE RESTRICT,
            "OrganizationPartyId" uuid NULL REFERENCES public.central_organization_directory("Id") ON DELETE RESTRICT,
            "OrganizationShareBps" integer NULL,
            "CollectionTotalRial" numeric NOT NULL,
            "TenantCollectionRial" numeric NOT NULL,
            "OrganizationCollectionRial" numeric NOT NULL,
            "OwnerPayoutRial" numeric NOT NULL,
            "BankRemittanceRial" numeric NOT NULL,
            "BrokeragePlacementRial" numeric NOT NULL,
            "LegacyOwnerInstructionId" uuid NULL UNIQUE REFERENCES public.payment_instructions("Id") ON DELETE RESTRICT,
            "LegacyBankInstructionId" uuid NULL UNIQUE REFERENCES public.payment_instructions("Id") ON DELETE RESTRICT,
            "CreatedAtUtc" timestamptz NOT NULL,
            FOREIGN KEY("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId")
                REFERENCES public.bank_loan_plan_brokerage_bindings("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId") ON DELETE RESTRICT,
            -- Intentionally public-only until an exact organizational acceptance
            -- is immutably captured on the accepted contract. Do not infer this
            -- from an active organization plan acceptance.
            CONSTRAINT ck_monthly_leg_plan_public_only CHECK (
                "OrganizationAcceptanceId" IS NULL AND "OrganizationPartyId" IS NULL
                AND "OrganizationShareBps" IS NULL AND "OrganizationCollectionRial"=0),
            CONSTRAINT ck_monthly_leg_plan_amounts CHECK (
                "CollectionTotalRial">0 AND "TenantCollectionRial">=0 AND "OrganizationCollectionRial">=0
                AND "OwnerPayoutRial">=0 AND "BankRemittanceRial">=0 AND "BrokeragePlacementRial">=0
                AND ("OwnerPayoutRial">0 OR "BankRemittanceRial">0)
                AND "CollectionTotalRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "TenantCollectionRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "OrganizationCollectionRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "OwnerPayoutRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "BankRemittanceRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "BrokeragePlacementRial"::text NOT IN ('NaN','Infinity','-Infinity')
                AND "CollectionTotalRial"=trunc("CollectionTotalRial") AND "TenantCollectionRial"=trunc("TenantCollectionRial")
                AND "OrganizationCollectionRial"=trunc("OrganizationCollectionRial")
                AND "OwnerPayoutRial"=trunc("OwnerPayoutRial") AND "BankRemittanceRial"=trunc("BankRemittanceRial")
                AND "BrokeragePlacementRial"=trunc("BrokeragePlacementRial")
                AND "CollectionTotalRial"="TenantCollectionRial"+"OrganizationCollectionRial"
                AND "CollectionTotalRial"="OwnerPayoutRial"+"BankRemittanceRial"+"BrokeragePlacementRial"),
            CONSTRAINT ck_monthly_leg_plan_legacy_component CHECK (
                ("OwnerPayoutRial">0)=("LegacyOwnerInstructionId" IS NOT NULL) AND
                ("BankRemittanceRial">0)=("LegacyBankInstructionId" IS NOT NULL) AND
                ("LegacyOwnerInstructionId" IS NULL OR "LegacyBankInstructionId" IS NULL OR "LegacyOwnerInstructionId"<>"LegacyBankInstructionId")),
            CONSTRAINT ck_monthly_leg_plan_party_separation CHECK ("TenantPartyId"<>"OwnerPartyId" AND
                "SettlementPartyId"<>"TenantPartyId" AND "SettlementPartyId"<>"OwnerPartyId" AND
                "SettlementPartyId"<>"BankPartnerId" AND "SettlementPartyId"<>"BrokerageId")
        );
        CREATE TABLE public.monthly_payment_legs (
            "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
            "PlanId" uuid NOT NULL REFERENCES public.monthly_payment_leg_plans("Id") ON DELETE RESTRICT,
            "Purpose" varchar(40) NOT NULL,
            "SourceKind" varchar(40) NOT NULL,
            "SourcePartyId" uuid NOT NULL,
            "DestinationKind" varchar(40) NOT NULL,
            "DestinationPartyId" uuid NOT NULL,
            "Mode" varchar(40) NOT NULL,
            "AmountRial" numeric NOT NULL CHECK ("AmountRial">0 AND "AmountRial"::text NOT IN ('NaN','Infinity','-Infinity') AND "AmountRial"=trunc("AmountRial")),
            "LegacyInstructionId" uuid NULL UNIQUE REFERENCES public.payment_instructions("Id") ON DELETE RESTRICT,
            UNIQUE("PlanId","Purpose"),
            CHECK("Id"<>"PlanId" AND ("LegacyInstructionId" IS NULL OR "Id"<>"LegacyInstructionId"))
        );
        CREATE FUNCTION public.guard_monthly_payment_leg_plan() RETURNS trigger
        LANGUAGE plpgsql SET search_path=pg_catalog,public AS $monthly_leg_plan_guard$
        BEGIN
          IF TG_OP<>'INSERT' THEN
            RAISE EXCEPTION 'Immutable monthly leg plan cannot be changed or deleted' USING ERRCODE='23514';
          END IF;
          IF NOT EXISTS(
              SELECT 1 FROM public.monthly_obligations o JOIN public.lease_contracts c ON c."Id"=o."ContractId"
              JOIN public.credit_application_brokerage_bindings accepted ON accepted."ApplicationId"=c."CreditApplicationId"
              JOIN public.bank_loan_plan_versions v ON v."Id"=accepted."PlanVersionId" AND v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion"
              JOIN public.lease_contract_schedule_months s ON s."ContractId"=c."Id" AND s."ContractMonthNumber"=o."ContractMonthNumber"
              WHERE o."Id"=NEW."ObligationId" AND o."ContractId"=NEW."ContractId"
                AND o."Status"='Open' AND c."Status"='Active' AND v."Scope"='Public'
                AND o."ContractMonthNumber"=NEW."ContractMonthNumber" AND o."DueAtUtc"=NEW."DueAtUtc"
                AND s."DueAtUtc"=o."DueAtUtc" AND s."OwnerPaymentRial"=NEW."OwnerPayoutRial" AND s."BankInterestRial"=NEW."BankRemittanceRial"
                AND accepted."PlanVersionId"=NEW."PlanVersionId" AND accepted."RelationshipId"=NEW."RelationshipId"
                AND accepted."BankPartnerId"=NEW."BankPartnerId" AND accepted."BrokerageId"=NEW."BrokerageId"
                AND c."TenantUserId"=NEW."TenantPartyId" AND c."OwnerUserId"=NEW."OwnerPartyId")
            OR (NEW."LegacyOwnerInstructionId" IS NOT NULL AND NOT EXISTS(
                SELECT 1 FROM public.monthly_obligation_components comp JOIN public.payment_instructions p ON p."Id"=comp."PaymentInstructionId"
                WHERE comp."MonthlyObligationId"=NEW."ObligationId" AND comp."Kind"='OwnerPayment' AND p."Id"=NEW."LegacyOwnerInstructionId"
                    AND p."ObligationId"=NEW."ObligationId" AND p."Status"='Created' AND p."AmountRial"=NEW."OwnerPayoutRial"))
            OR (NEW."LegacyBankInstructionId" IS NOT NULL AND NOT EXISTS(
                SELECT 1 FROM public.monthly_obligation_components comp JOIN public.payment_instructions p ON p."Id"=comp."PaymentInstructionId"
                WHERE comp."MonthlyObligationId"=NEW."ObligationId" AND comp."Kind"='BankInterest' AND p."Id"=NEW."LegacyBankInstructionId"
                    AND p."ObligationId"=NEW."ObligationId" AND p."Status"='Created' AND p."AmountRial"=NEW."BankRemittanceRial"))
          THEN RAISE EXCEPTION 'Monthly leg plan does not match exact accepted contract and obligation' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $monthly_leg_plan_guard$;
        CREATE TRIGGER monthly_payment_leg_plan_guard BEFORE INSERT OR UPDATE OR DELETE
          ON public.monthly_payment_leg_plans FOR EACH ROW EXECUTE FUNCTION public.guard_monthly_payment_leg_plan();

        CREATE FUNCTION public.guard_monthly_payment_leg() RETURNS trigger
        LANGUAGE plpgsql SET search_path=pg_catalog,public AS $monthly_leg_guard$
        BEGIN
          IF TG_OP<>'INSERT' THEN
            RAISE EXCEPTION 'Immutable monthly leg cannot be changed or deleted' USING ERRCODE='23514';
          END IF;
          IF NOT EXISTS(
              SELECT 1 FROM public.monthly_payment_leg_plans p WHERE p."Id"=NEW."PlanId" AND (
                (NEW."Purpose"='TenantMonthly' AND NEW."Mode"='GatewayCollection'
                  AND NEW."SourceKind"='Tenant' AND NEW."SourcePartyId"=p."TenantPartyId"
                  AND NEW."DestinationKind"='CharKhooneSettlement' AND NEW."DestinationPartyId"=p."SettlementPartyId"
                  AND NEW."AmountRial"=p."TenantCollectionRial" AND NEW."LegacyInstructionId" IS NULL) OR
                (NEW."Purpose"='OwnerPayout' AND NEW."Mode"='AuthorizedTransfer'
                  AND NEW."SourceKind"='CharKhooneSettlement' AND NEW."SourcePartyId"=p."SettlementPartyId"
                  AND NEW."DestinationKind"='Owner' AND NEW."DestinationPartyId"=p."OwnerPartyId"
                  AND NEW."AmountRial"=p."OwnerPayoutRial" AND NEW."LegacyInstructionId"=p."LegacyOwnerInstructionId") OR
                (NEW."Purpose"='BankRemittance' AND NEW."Mode"='AuthorizedTransfer'
                  AND NEW."SourceKind"='CharKhooneSettlement' AND NEW."SourcePartyId"=p."SettlementPartyId"
                  AND NEW."DestinationKind"='Bank' AND NEW."DestinationPartyId"=p."BankPartnerId"
                  AND NEW."AmountRial"=p."BankRemittanceRial" AND NEW."LegacyInstructionId"=p."LegacyBankInstructionId") OR
                (NEW."Purpose"='BrokeragePlacement' AND NEW."Mode"='AuthorizedTransfer'
                  AND NEW."SourceKind"='CharKhooneSettlement' AND NEW."SourcePartyId"=p."SettlementPartyId"
                  AND NEW."DestinationKind"='Brokerage' AND NEW."DestinationPartyId"=p."BrokerageId"
                  AND NEW."AmountRial"=p."BrokeragePlacementRial" AND NEW."LegacyInstructionId" IS NULL)))
          THEN RAISE EXCEPTION 'Monthly leg does not match exact approved candidate plan' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $monthly_leg_guard$;
        CREATE TRIGGER monthly_payment_leg_guard BEFORE INSERT OR UPDATE OR DELETE
          ON public.monthly_payment_legs FOR EACH ROW EXECUTE FUNCTION public.guard_monthly_payment_leg();
        -- No new grants; candidate planning is disabled and unregistered.
        """);

    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $monthly_leg_down$ BEGIN
          IF EXISTS(SELECT 1 FROM public.monthly_payment_leg_plans) OR EXISTS(SELECT 1 FROM public.monthly_payment_legs) THEN
            RAISE EXCEPTION 'Cannot remove immutable monthly payment leg planning history';
          END IF;
        END; $monthly_leg_down$;
        DROP TABLE public.monthly_payment_legs;
        DROP TABLE public.monthly_payment_leg_plans;
        DROP FUNCTION public.guard_monthly_payment_leg();
        DROP FUNCTION public.guard_monthly_payment_leg_plan();
        """);
}
