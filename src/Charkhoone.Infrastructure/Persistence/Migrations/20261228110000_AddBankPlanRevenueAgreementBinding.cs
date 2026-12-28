using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261228110000_AddBankPlanRevenueAgreementBinding")]
public sealed class AddBankPlanRevenueAgreementBinding:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE public.central_bank_plan_drafts ADD COLUMN "RevenueAgreementId" uuid NULL REFERENCES public.partner_revenue_agreements("Id") ON DELETE RESTRICT;
      CREATE TABLE public.bank_plan_revenue_agreement_bindings(
        "PlanVersionId" uuid PRIMARY KEY REFERENCES public.bank_loan_plan_versions("Id") ON DELETE RESTRICT,
        "AgreementId" uuid NOT NULL REFERENCES public.partner_revenue_agreements("Id") ON DELETE RESTRICT,
        "BankPartnerId" uuid NOT NULL REFERENCES public.central_bank_directory("Id") ON DELETE RESTRICT,
        "BoundAtUtc" timestamptz NOT NULL
      );
      CREATE FUNCTION public.guard_draft_revenue_agreement() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
      BEGIN
        IF TG_OP='UPDATE' AND OLD."PublishedAtUtc" IS NOT NULL AND NEW."RevenueAgreementId" IS DISTINCT FROM OLD."RevenueAgreementId" THEN
          RAISE EXCEPTION 'Published revenue agreement is immutable' USING ERRCODE='23514';
        END IF;
        IF NEW."RevenueAgreementId" IS NOT NULL AND NOT EXISTS(SELECT 1 FROM public.partner_revenue_agreements a
          WHERE a."Id"=NEW."RevenueAgreementId" AND a."BankDirectoryId"=NEW."PartnerId" AND a."BrokerageId" IS NULL) THEN
          RAISE EXCEPTION 'Revenue agreement belongs to another partner' USING ERRCODE='23514';
        END IF;
        RETURN NEW;
      END;$g$;
      CREATE TRIGGER bank_draft_revenue_agreement_guard BEFORE INSERT OR UPDATE OF "RevenueAgreementId" ON public.central_bank_plan_drafts
        FOR EACH ROW EXECUTE FUNCTION public.guard_draft_revenue_agreement();
      REVOKE ALL ON FUNCTION public.guard_draft_revenue_agreement() FROM PUBLIC;
      CREATE FUNCTION public.guard_bank_plan_revenue_agreement() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
      BEGIN
        IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Published revenue agreement is immutable' USING ERRCODE='23514'; END IF;
        IF NOT EXISTS(SELECT 1 FROM public.central_bank_plan_drafts d
          JOIN public.bank_loan_plan_versions v ON v."Id"=d."Id" AND v."BankId"=d."BankId"
          JOIN public.central_bank_directory b ON b."Id"=d."PartnerId" AND b."BankId"=v."BankId"
          JOIN public.partner_revenue_agreements a ON a."Id"=d."RevenueAgreementId" AND a."BankDirectoryId"=b."Id" AND a."BrokerageId" IS NULL
          WHERE v."Id"=NEW."PlanVersionId" AND v."Status"='Published' AND d."PublishedAtUtc" IS NOT NULL
          AND NEW."BankPartnerId"=b."Id" AND NEW."AgreementId"=a."Id") THEN
          RAISE EXCEPTION 'Revenue agreement must match exact published bank draft' USING ERRCODE='23514';
        END IF;
        RETURN NEW;
      END;$g$;
      CREATE TRIGGER bank_plan_revenue_agreement_guard BEFORE INSERT OR UPDATE OR DELETE ON public.bank_plan_revenue_agreement_bindings
        FOR EACH ROW EXECUTE FUNCTION public.guard_bank_plan_revenue_agreement();
      REVOKE ALL ON FUNCTION public.guard_bank_plan_revenue_agreement() FROM PUBLIC;
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.bank_plan_revenue_agreement_bindings) OR EXISTS(SELECT 1 FROM public.central_bank_plan_drafts WHERE "RevenueAgreementId" IS NOT NULL) THEN RAISE EXCEPTION 'Cannot remove revenue agreement bindings'; END IF; END $$;
      DROP TABLE public.bank_plan_revenue_agreement_bindings;
      DROP FUNCTION public.guard_bank_plan_revenue_agreement();
      DROP TRIGGER bank_draft_revenue_agreement_guard ON public.central_bank_plan_drafts;
      DROP FUNCTION public.guard_draft_revenue_agreement();
      ALTER TABLE public.central_bank_plan_drafts DROP COLUMN "RevenueAgreementId";
      """);
}
