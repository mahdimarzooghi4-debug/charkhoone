using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261228111000_AddCatalogOnlyBankPlanPublication")]
public sealed class AddCatalogOnlyBankPlanPublication:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE public.bank_loan_plan_versions ADD COLUMN "CatalogOnly" boolean NOT NULL DEFAULT false;
      ALTER TABLE public.bank_loan_plan_versions ADD CONSTRAINT ck_catalog_only_structured CHECK(NOT "CatalogOnly" OR "StructuredDetailsJson" IS NOT NULL);
      CREATE FUNCTION public.reject_catalog_plan_contract_selection() RETURNS trigger LANGUAGE plpgsql SET search_path=pg_catalog,public AS $guard$
      BEGIN
        IF EXISTS(SELECT 1 FROM public.bank_loan_plan_versions p WHERE p."PlanId"=NEW."BankLoanPlanId" AND p."Version"=NEW."BankLoanPlanVersion" AND p."CatalogOnly") THEN
          RAISE EXCEPTION 'Catalog-only plan cannot fund or bind a credit application';
        END IF; RETURN NEW;
      END; $guard$;
      CREATE TRIGGER reject_catalog_plan_selection BEFORE INSERT OR UPDATE OF "BankLoanPlanId","BankLoanPlanVersion" ON public.credit_applications
        FOR EACH ROW EXECUTE FUNCTION public.reject_catalog_plan_contract_selection();
      CREATE FUNCTION public.guard_catalog_plan_mark() RETURNS trigger LANGUAGE plpgsql AS $guard$
      BEGIN IF NEW."CatalogOnly" IS DISTINCT FROM OLD."CatalogOnly" THEN RAISE EXCEPTION 'Published catalog status is immutable; publish a new version'; END IF; RETURN NEW; END; $guard$;
      CREATE TRIGGER catalog_plan_mark_immutable BEFORE UPDATE OF "CatalogOnly" ON public.bank_loan_plan_versions FOR EACH ROW EXECUTE FUNCTION public.guard_catalog_plan_mark();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.bank_loan_plan_versions WHERE "CatalogOnly") THEN RAISE EXCEPTION 'Cannot remove catalog publication history'; END IF; END $$;
      DROP TRIGGER catalog_plan_mark_immutable ON public.bank_loan_plan_versions;
      DROP FUNCTION public.guard_catalog_plan_mark();
      DROP TRIGGER reject_catalog_plan_selection ON public.credit_applications;
      DROP FUNCTION public.reject_catalog_plan_contract_selection();
      ALTER TABLE public.bank_loan_plan_versions DROP CONSTRAINT ck_catalog_only_structured;
      ALTER TABLE public.bank_loan_plan_versions DROP COLUMN "CatalogOnly";
      """);
}
