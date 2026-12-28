using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261228124500_AdminDeclaredBrokeragePlatformRevenue")]
public sealed class AdminDeclaredBrokeragePlatformRevenue:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.brokerage_platform_revenue_declarations(
          "Id" uuid PRIMARY KEY CHECK("Id"<>'00000000-0000-0000-0000-000000000000'),
          "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
          "AgreementId" uuid NOT NULL REFERENCES public.partner_revenue_agreements("Id") ON DELETE RESTRICT,
          "PersianYear" integer NOT NULL CHECK("PersianYear" BETWEEN 1300 AND 1600),
          "PersianMonth" integer NOT NULL CHECK("PersianMonth" BETWEEN 1 AND 12),
          "EligibleOn" date NOT NULL,
          "AmountRial" numeric NOT NULL CHECK("AmountRial">0 AND "AmountRial"<=1000000000000000 AND "AmountRial"=trunc("AmountRial")),
          "DeclaredBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
          "DeclaredAtUtc" timestamptz NOT NULL,
          UNIQUE("AgreementId","PersianYear","PersianMonth")
        );
        CREATE FUNCTION public.guard_brokerage_platform_revenue_declaration() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable platform share declaration' USING ERRCODE='23514'; END IF;
          IF NOT EXISTS(SELECT 1 FROM public.partner_revenue_agreements a JOIN public.brokerage_partners b ON b."Id"=a."BrokerageId"
             WHERE a."Id"=NEW."AgreementId" AND a."BrokerageId"=NEW."BrokerageId" AND a."BankDirectoryId" IS NULL AND a."RatePercent">0 AND b."IsActive"
             AND NEW."EligibleOn">=a."StartsOn" AND (a."EndsOn" IS NULL OR NEW."EligibleOn"<=a."EndsOn")
             AND NEW."EligibleOn"<=(NEW."DeclaredAtUtc" AT TIME ZONE 'Asia/Tehran')::date)
          OR EXISTS(SELECT 1 FROM public.approved_payment_execution_claims c WHERE c."InstructionId"=NEW."Id")
          OR EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_requests r WHERE r."Id"=NEW."Id" OR
             (r."AgreementId"=NEW."AgreementId" AND r."PersianYear"=NEW."PersianYear" AND r."PersianMonth"=NEW."PersianMonth"))
          THEN RAISE EXCEPTION 'Invalid agreement or pre-existing share history' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END;$g$;
        CREATE TRIGGER brokerage_platform_revenue_declaration_guard BEFORE INSERT OR UPDATE OR DELETE ON public.brokerage_platform_revenue_declarations
          FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_platform_revenue_declaration();
        REVOKE ALL ON FUNCTION public.guard_brokerage_platform_revenue_declaration() FROM PUBLIC;
        CREATE FUNCTION public.guard_brokerage_platform_revenue_declared_request() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
        BEGIN
          IF NOT EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_declarations d WHERE d."Id"=NEW."Id"
             AND d."BrokerageId"=NEW."BrokerageId" AND d."AgreementId"=NEW."AgreementId" AND d."PersianYear"=NEW."PersianYear" AND d."PersianMonth"=NEW."PersianMonth"
             AND d."EligibleOn"=NEW."EligibleOn" AND d."AmountRial"=NEW."AmountRial" AND d."DeclaredAtUtc"<=NEW."RequestedAtUtc")
          THEN RAISE EXCEPTION 'Payment request must match an admin declaration' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END;$g$;
        CREATE TRIGGER brokerage_platform_revenue_declared_request_guard BEFORE INSERT ON public.brokerage_platform_revenue_requests
          FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_platform_revenue_declared_request();
        REVOKE ALL ON FUNCTION public.guard_brokerage_platform_revenue_declared_request() FROM PUBLIC;
        CREATE FUNCTION public.guard_brokerage_platform_revenue_declared_claim() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
        BEGIN
          IF NEW."Purpose"='BrokeragePlatformRevenue' AND NOT EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_declarations d
            JOIN public.brokerage_platform_revenue_requests r ON r."Id"=d."Id" AND r."AmountRial"=d."AmountRial" AND r."BrokerageId"=d."BrokerageId"
            WHERE d."Id"=NEW."InstructionId" AND d."AmountRial"=NEW."AmountRial" AND d."BrokerageId"=NEW."SourcePartyId")
          THEN RAISE EXCEPTION 'No administrator-approved platform share' USING ERRCODE='23514'; END IF;
          IF NEW."Purpose"<>'BrokeragePlatformRevenue' AND EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_declarations d WHERE d."Id"=NEW."InstructionId")
          THEN RAISE EXCEPTION 'Platform share declaration cannot execute as another purpose' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END;$g$;
        CREATE TRIGGER brokerage_platform_revenue_declared_claim_guard BEFORE INSERT ON public.approved_payment_execution_claims
          FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_platform_revenue_declared_claim();
        REVOKE ALL ON FUNCTION public.guard_brokerage_platform_revenue_declared_claim() FROM PUBLIC;
        CREATE VIEW public.brokerage_platform_revenue_declaration_read WITH (security_barrier=true) AS
          SELECT d."Id",d."BrokerageId",d."AgreementId",d."PersianYear",d."PersianMonth",d."AmountRial",a."ContractReference",
            true AS "DeclaredByAdmin",r."Id" IS NOT NULL AS "PaymentRequested",r."ConfirmedAtUtc"
          FROM public.brokerage_platform_revenue_declarations d JOIN public.partner_revenue_agreements a ON a."Id"=d."AgreementId"
          LEFT JOIN public.brokerage_platform_revenue_read r ON r."Id"=d."Id" AND r."BrokerageId"=d."BrokerageId" AND r."AmountRial"=d."AmountRial"
          UNION ALL
          SELECT r."Id",r."BrokerageId",r."AgreementId",r."PersianYear",r."PersianMonth",r."AmountRial",r."ContractReference",
            false AS "DeclaredByAdmin",true AS "PaymentRequested",r."ConfirmedAtUtc"
          FROM public.brokerage_platform_revenue_read r WHERE NOT EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_declarations d WHERE d."Id"=r."Id");
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_declarations) THEN RAISE EXCEPTION 'Cannot remove declaration history'; END IF; END $$;
        DROP TRIGGER brokerage_platform_revenue_declared_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_brokerage_platform_revenue_declared_claim();
        DROP TRIGGER brokerage_platform_revenue_declared_request_guard ON public.brokerage_platform_revenue_requests;
        DROP FUNCTION public.guard_brokerage_platform_revenue_declared_request();
        DROP VIEW public.brokerage_platform_revenue_declaration_read;
        DROP TABLE public.brokerage_platform_revenue_declarations;
        DROP FUNCTION public.guard_brokerage_platform_revenue_declaration();
        """);
}
