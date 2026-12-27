using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227174000_AddStructuredContractPayerTerms")]
public sealed class AddStructuredContractPayerTerms:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.structured_contract_payer_terms (
          "ContractId" uuid PRIMARY KEY REFERENCES public.lease_contract_terms("ContractId") ON DELETE RESTRICT,
          "ApplicationId" uuid NOT NULL UNIQUE REFERENCES public.credit_applications("Id") ON DELETE RESTRICT,
          "ApplicantUserId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
          "PlanVersionId" uuid NOT NULL REFERENCES public.bank_loan_plan_versions("Id") ON DELETE RESTRICT,
          "PlanId" uuid NOT NULL,"PlanVersion" varchar(64) NOT NULL,
          "BankPartnerId" uuid NOT NULL REFERENCES public.central_bank_directory("Id") ON DELETE RESTRICT,
          "BankId" varchar(128) NOT NULL,
          "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
          "RelationshipId" uuid NOT NULL REFERENCES public.central_bank_brokerage_relationships("Id") ON DELETE RESTRICT,
          "Scope" text NOT NULL CHECK ("Scope" IN ('Public','Organizational')),
          "ConsentId" uuid UNIQUE REFERENCES public.organization_case_plan_consents("Id") ON DELETE RESTRICT,
          "OrganizationId" uuid REFERENCES public.central_organization_directory("Id") ON DELETE RESTRICT,
          "AcceptanceId" uuid REFERENCES public.organization_plan_acceptances("Id") ON DELETE RESTRICT,
          "OrganizationShareBps" int NOT NULL CHECK ("OrganizationShareBps" BETWEEN 0 AND 10000),
          "TenantShareBps" int NOT NULL CHECK ("TenantShareBps"=10000-"OrganizationShareBps"),
          "AnnualRatePercent" varchar(8) NOT NULL CHECK ("AnnualRatePercent" ~ '^[0-9]{1,3}(\.[0-9]{1,4})?$' AND "AnnualRatePercent"::numeric BETWEEN 0 AND 100),
          "SourceReference" varchar(256) NOT NULL CHECK (btrim("SourceReference")<>''),
          "PayerTermsReference" varchar(256) NOT NULL CHECK (btrim("PayerTermsReference")<>''),
          "EvidenceProvider" varchar(128) NOT NULL CHECK (btrim("EvidenceProvider")<>'' AND lower("EvidenceProvider") NOT IN ('unavailable','development-mock')),
          "CapturedAtUtc" timestamptz NOT NULL,
          CHECK (("Scope"='Public' AND "ConsentId" IS NULL AND "OrganizationId" IS NULL AND "AcceptanceId" IS NULL AND "OrganizationShareBps"=0)
             OR ("Scope"='Organizational' AND "ConsentId" IS NOT NULL AND "OrganizationId" IS NOT NULL AND "AcceptanceId" IS NOT NULL))
        );
        CREATE TABLE public.structured_contract_payer_months (
          "ContractId" uuid NOT NULL REFERENCES public.structured_contract_payer_terms("ContractId") ON DELETE RESTRICT,
          "ContractMonthNumber" int NOT NULL CHECK ("ContractMonthNumber" BETWEEN 1 AND 12),
          "DueAtUtc" timestamptz NOT NULL,
          "TenantMonthlyPaymentRial" numeric NOT NULL,
          "OrganizationPaymentRial" numeric NOT NULL,
          "TenantPaymentRial" numeric NOT NULL,
          "OrganizationShareBps" int NOT NULL CHECK ("OrganizationShareBps" BETWEEN 0 AND 10000),
          PRIMARY KEY ("ContractId","ContractMonthNumber"),
          FOREIGN KEY ("ContractId","ContractMonthNumber") REFERENCES public.lease_contract_schedule_months("ContractId","ContractMonthNumber") ON DELETE RESTRICT,
          CHECK ("TenantMonthlyPaymentRial">=0 AND "TenantMonthlyPaymentRial"=trunc("TenantMonthlyPaymentRial")
            AND "TenantMonthlyPaymentRial"::text NOT IN ('NaN','Infinity','-Infinity')
            AND "OrganizationPaymentRial">=0 AND "OrganizationPaymentRial"=trunc("OrganizationPaymentRial")
            AND "OrganizationPaymentRial"::text NOT IN ('NaN','Infinity','-Infinity')
            AND "TenantPaymentRial">=0 AND "TenantPaymentRial"=trunc("TenantPaymentRial")
            AND "TenantPaymentRial"::text NOT IN ('NaN','Infinity','-Infinity')),
          CHECK ("OrganizationPaymentRial"=floor("TenantMonthlyPaymentRial"*"OrganizationShareBps"/10000)
            AND "TenantPaymentRial"="TenantMonthlyPaymentRial"-"OrganizationPaymentRial")
        );
        CREATE FUNCTION public.validate_structured_contract_payer_terms() RETURNS trigger LANGUAGE plpgsql
          AS $payer$ BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM public.lease_contract_terms t
                JOIN public.lease_contracts c ON c."Id"=t."ContractId"
                JOIN public.credit_applications a ON a."Id"=c."CreditApplicationId" AND a."ApplicantUserId"=c."TenantUserId"
                JOIN public.bank_loan_plan_versions p ON p."Id"=NEW."PlanVersionId" AND p."PlanId"=a."BankLoanPlanId" AND p."Version"=a."BankLoanPlanVersion"
                  AND p."PlanId"=c."BankLoanPlanId" AND p."Version"=c."BankLoanPlanVersion"
                JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id" AND b."PlanVersionId"=p."Id"
                JOIN public.bank_loan_plan_brokerage_bindings pb ON pb."PlanVersionId"=p."Id" AND pb."RelationshipId"=b."RelationshipId"
                  AND pb."BankPartnerId"=b."BankPartnerId" AND pb."BrokerageId"=b."BrokerageId"
                WHERE t."ContractId"=NEW."ContractId" AND t."SourceReference"=NEW."SourceReference" AND t."CapturedAtUtc"=NEW."CapturedAtUtc"
                  AND t."TermMonths"=12 AND t."Calendar"='Persian' AND c."Status"='Draft'
                  AND a."Id"=NEW."ApplicationId" AND a."ApplicantUserId"=NEW."ApplicantUserId" AND a."Status"='PropertyContractPending'
                  AND p."PlanId"=NEW."PlanId" AND p."Version"=NEW."PlanVersion" AND p."BankId"=NEW."BankId"
                  AND p."Scope"=NEW."Scope" AND p."TermMonths"=12 AND p."StructuredDetailsJson" IS NOT NULL
                  AND p."StructuredDetailsJson"::jsonb->>'annualRatePercent'=NEW."AnnualRatePercent"
                  AND b."RelationshipId"=NEW."RelationshipId" AND b."BankPartnerId"=NEW."BankPartnerId" AND b."BrokerageId"=NEW."BrokerageId"
                  AND ((NEW."Scope"='Public' AND NOT EXISTS(SELECT 1 FROM public.organization_case_plan_consents s
                            WHERE s."ApplicationId"=a."Id" AND s."WithdrawnAtUtc" IS NULL))
                    OR (NEW."Scope"='Organizational' AND EXISTS(
                         SELECT 1 FROM public.organization_case_plan_consents s
                         JOIN public.organization_plan_acceptances x ON x."Id"=s."AcceptanceId" AND x."PlanVersionId"=s."PlanVersionId"
                             AND x."OrganizationId"=s."OrganizationId" AND x."OrganizationShareBps"=s."OrganizationShareBps"
                         JOIN public.bank_loan_plan_organizations o ON o."PlanVersionId"=p."Id" AND o."OrganizationId"=s."OrganizationId"
                         WHERE s."Id"=NEW."ConsentId" AND s."ApplicationId"=a."Id" AND s."ApplicantUserId"=a."ApplicantUserId"
                           AND s."PlanVersionId"=p."Id" AND s."BoundAtUtc"=b."AcceptedAtUtc" AND s."WithdrawnAtUtc" IS NULL
                           AND s."OrganizationId"=NEW."OrganizationId" AND s."AcceptanceId"=NEW."AcceptanceId"
                           AND s."OrganizationShareBps"=NEW."OrganizationShareBps" AND s."TenantShareBps"=NEW."TenantShareBps")))
            ) THEN RAISE EXCEPTION 'Structured payer terms do not match exact selected contract evidence'; END IF;
            RETURN NEW;
          END; $payer$;
        CREATE TRIGGER structured_contract_payer_terms_exact BEFORE INSERT ON public.structured_contract_payer_terms
          FOR EACH ROW EXECUTE FUNCTION public.validate_structured_contract_payer_terms();
        CREATE FUNCTION public.validate_structured_contract_payer_month() RETURNS trigger LANGUAGE plpgsql
          AS $payer$ BEGIN
            IF NOT EXISTS(SELECT 1 FROM public.structured_contract_payer_terms p JOIN public.lease_contract_schedule_months m
                ON m."ContractId"=p."ContractId" WHERE p."ContractId"=NEW."ContractId" AND p."OrganizationShareBps"=NEW."OrganizationShareBps"
                AND m."ContractMonthNumber"=NEW."ContractMonthNumber" AND m."DueAtUtc"=NEW."DueAtUtc")
            THEN RAISE EXCEPTION 'Structured payer month does not match exact contract schedule and share'; END IF;
            RETURN NEW;
          END; $payer$;
        CREATE TRIGGER structured_contract_payer_month_exact BEFORE INSERT ON public.structured_contract_payer_months
          FOR EACH ROW EXECUTE FUNCTION public.validate_structured_contract_payer_month();
        CREATE FUNCTION public.validate_structured_contract_payer_complete() RETURNS trigger LANGUAGE plpgsql
          AS $payer$ BEGIN
            IF (SELECT count(*) FROM public.structured_contract_payer_months WHERE "ContractId"=NEW."ContractId")<>12
            THEN RAISE EXCEPTION 'Structured contract requires exactly twelve authoritative payer months'; END IF;
            RETURN NULL;
          END; $payer$;
        CREATE CONSTRAINT TRIGGER structured_contract_payer_terms_complete AFTER INSERT ON public.structured_contract_payer_terms
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION public.validate_structured_contract_payer_complete();
        CREATE FUNCTION public.reject_structured_contract_payer_mutation() RETURNS trigger LANGUAGE plpgsql
          AS $payer$ BEGIN RAISE EXCEPTION 'Structured contract payer history is immutable'; END; $payer$;
        CREATE TRIGGER structured_contract_payer_terms_immutable BEFORE UPDATE OR DELETE ON public.structured_contract_payer_terms
          FOR EACH ROW EXECUTE FUNCTION public.reject_structured_contract_payer_mutation();
        CREATE TRIGGER structured_contract_payer_months_immutable BEFORE UPDATE OR DELETE ON public.structured_contract_payer_months
          FOR EACH ROW EXECUTE FUNCTION public.reject_structured_contract_payer_mutation();
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.structured_contract_payer_terms)
          THEN RAISE EXCEPTION 'Cannot remove structured contract payer history'; END IF; END $$;
        DROP TABLE public.structured_contract_payer_months;
        DROP TABLE public.structured_contract_payer_terms;
        DROP FUNCTION public.reject_structured_contract_payer_mutation();
        DROP FUNCTION public.validate_structured_contract_payer_complete();
        DROP FUNCTION public.validate_structured_contract_payer_month();
        DROP FUNCTION public.validate_structured_contract_payer_terms();
        """);
}
