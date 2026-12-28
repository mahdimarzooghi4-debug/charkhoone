using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261228114000_AddBrokeragePlatformRevenueRequests")]
public sealed class AddBrokeragePlatformRevenueRequests:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.brokerage_platform_revenue_requests(
            "Id" uuid PRIMARY KEY CHECK("Id"<>'00000000-0000-0000-0000-000000000000'),
            "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
            "AgreementId" uuid NOT NULL REFERENCES public.partner_revenue_agreements("Id") ON DELETE RESTRICT,
            "PersianYear" integer NOT NULL CHECK("PersianYear" BETWEEN 1300 AND 1600),
            "PersianMonth" integer NOT NULL CHECK("PersianMonth" BETWEEN 1 AND 12),
            "EligibleOn" date NOT NULL,
            "AmountRial" numeric NOT NULL CHECK("AmountRial">0 AND "AmountRial"<=1000000000000000 AND "AmountRial"=trunc("AmountRial")),
            "RequestedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RequestedAtUtc" timestamptz NOT NULL,
            UNIQUE("AgreementId","PersianYear","PersianMonth")
        );
        CREATE FUNCTION public.guard_brokerage_platform_revenue_request() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable platform share request' USING ERRCODE='23514'; END IF;
          IF NOT EXISTS(SELECT 1 FROM public.partner_revenue_agreements a JOIN public.brokerage_partners b ON b."Id"=a."BrokerageId"
             JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id" AND s."UserId"=NEW."RequestedBy" AND s."Role"='manager' AND s."IsActive"
             WHERE a."Id"=NEW."AgreementId" AND a."BrokerageId"=NEW."BrokerageId" AND a."BankDirectoryId" IS NULL AND a."RatePercent">0 AND b."IsActive"
             AND NEW."EligibleOn">=a."StartsOn" AND (a."EndsOn" IS NULL OR NEW."EligibleOn"<=a."EndsOn")
             AND NEW."EligibleOn"<=(NEW."RequestedAtUtc" AT TIME ZONE 'Asia/Tehran')::date)
          THEN RAISE EXCEPTION 'Wrong brokerage or agreement for declared revenue' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END;$g$;
        CREATE TRIGGER brokerage_platform_revenue_request_guard BEFORE INSERT OR UPDATE OR DELETE ON public.brokerage_platform_revenue_requests
          FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_platform_revenue_request();
        REVOKE ALL ON FUNCTION public.guard_brokerage_platform_revenue_request() FROM PUBLIC;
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
                (("Purpose"::text = ANY (ARRAY['BrokerageMonthlyProfitReturn'::text,'BrokeragePlatformRevenue'::text]) AND "ContractId" IS NULL AND "ApprovalId" <> "InstructionId") OR
                 ("Purpose"::text <> ALL (ARRAY['BrokerageMonthlyProfitReturn'::text,'BrokeragePlatformRevenue'::text]) AND ("Purpose" = 'MembershipFee' OR "ContractId" IS NOT NULL)))),
          ADD CONSTRAINT ck_approved_payment_claim_route CHECK (
                ("Purpose" = 'TenantContribution' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'TenantMonthly' AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'OrganizationShare' AND "SourceKind" = 'Organization' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'BankFunding' AND "SourceKind" = 'Bank' AND "DestinationKind" = 'Brokerage' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'OwnerPayout' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Owner' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BankRemittance' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Bank' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BrokeragePlacement' AND "SourceKind" = 'CharKhooneSettlement' AND "DestinationKind" = 'Brokerage' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose"::text = ANY (ARRAY['BrokerageReturn'::text,'BrokerageMonthlyProfitReturn'::text]) AND "SourceKind" = 'Brokerage' AND "DestinationKind" = 'CharKhooneSettlement' AND "Mode" = 'AuthorizedTransfer') OR
                ("Purpose" = 'BrokeragePlatformRevenue' AND "SourceKind" = 'Brokerage' AND "DestinationKind" = 'CharKhooneRevenue' AND "Mode" = 'GatewayCollection') OR
                ("Purpose" = 'MembershipFee'  AND "SourceKind" = 'Tenant' AND "DestinationKind" = 'CharKhooneRevenue' AND "Mode" = 'GatewayCollection'));


        CREATE VIEW public.brokerage_platform_revenue_read WITH (security_barrier=true) AS
          SELECT r."Id",r."BrokerageId",r."AgreementId",r."PersianYear",r."PersianMonth",r."AmountRial",a."ContractReference",e."ConfirmedAtUtc"
          FROM public.brokerage_platform_revenue_requests r JOIN public.partner_revenue_agreements a ON a."Id"=r."AgreementId"
          LEFT JOIN public.brokerage_confirmed_approved_payment_evidence e ON e."InstructionId"=r."Id" AND e."Purpose"='BrokeragePlatformRevenue'
            AND e."SourceKind"='Brokerage' AND e."SourcePartyId"=r."BrokerageId" AND e."DestinationKind"='CharKhooneRevenue' AND e."AmountRial"=r."AmountRial";
        CREATE FUNCTION public.guard_brokerage_platform_revenue_claim() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
        BEGIN
          IF NEW."Purpose"='BrokeragePlatformRevenue' THEN
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_requests r WHERE r."Id"=NEW."InstructionId"
                AND r."BrokerageId"=NEW."SourcePartyId" AND r."AmountRial"=NEW."AmountRial" AND NEW."ApprovalId"<>r."Id" AND NEW."ApprovalId"<>r."AgreementId"
                AND NEW."CreatedAtUtc">=r."RequestedAtUtc") THEN RAISE EXCEPTION 'Wrong exact platform share request' USING ERRCODE='23514'; END IF;
          ELSIF EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_requests r WHERE r."Id"=NEW."InstructionId") THEN RAISE EXCEPTION 'Platform share request cannot execute as another purpose' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END;$g$;
        CREATE TRIGGER brokerage_platform_revenue_claim_guard BEFORE INSERT ON public.approved_payment_execution_claims FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_platform_revenue_claim();
        REVOKE ALL ON FUNCTION public.guard_brokerage_platform_revenue_claim() FROM PUBLIC;
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.brokerage_platform_revenue_requests) THEN RAISE EXCEPTION 'Cannot remove platform share history'; END IF; END $$;
        DROP TRIGGER brokerage_platform_revenue_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_brokerage_platform_revenue_claim();
        DROP VIEW public.brokerage_platform_revenue_read;
        DROP TABLE public.brokerage_platform_revenue_requests;
        DROP FUNCTION public.guard_brokerage_platform_revenue_request();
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

        """);
}
