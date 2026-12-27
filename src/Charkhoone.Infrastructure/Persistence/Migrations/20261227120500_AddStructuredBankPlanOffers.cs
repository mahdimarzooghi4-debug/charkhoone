using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227120500_AddStructuredBankPlanOffers")]
public sealed class AddStructuredBankPlanOffers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE bank_loan_plan_versions ADD COLUMN "StructuredDetailsJson" text;
        ALTER TABLE bank_loan_plan_versions ADD CONSTRAINT ck_structured_bank_plan_offer
          CHECK ("StructuredDetailsJson" IS NULL OR
            (length("StructuredDetailsJson") <= 8192 AND jsonb_typeof("StructuredDetailsJson"::jsonb)='object'
             AND "TermMonths" BETWEEN 1 AND 120
             AND ("StructuredDetailsJson"::jsonb->>'scope') IS NOT NULL
             AND ("StructuredDetailsJson"::jsonb->>'scope')="Scope"
             AND ("StructuredDetailsJson"::jsonb->>'termMonths') IS NOT NULL
             AND ("StructuredDetailsJson"::jsonb->>'termMonths')::int="TermMonths"));
        CREATE FUNCTION protect_structured_bank_plan_offer() RETURNS trigger LANGUAGE plpgsql AS $$
          BEGIN
            IF OLD."StructuredDetailsJson" IS NOT NULL AND
                (NEW."StructuredDetailsJson" IS DISTINCT FROM OLD."StructuredDetailsJson" OR
                 NEW."BankId" IS DISTINCT FROM OLD."BankId" OR NEW."PlanId" IS DISTINCT FROM OLD."PlanId" OR
                 NEW."Version" IS DISTINCT FROM OLD."Version" OR NEW."Scope" IS DISTINCT FROM OLD."Scope" OR
                 NEW."TermMonths" IS DISTINCT FROM OLD."TermMonths" OR NEW."Title" IS DISTINCT FROM OLD."Title" OR
                 NEW."InterestTerms" IS DISTINCT FROM OLD."InterestTerms") THEN
                RAISE EXCEPTION 'Structured bank offer is immutable; publish a new version';
            END IF;
            IF OLD."StructuredDetailsJson" IS NULL AND NEW."StructuredDetailsJson" IS NOT NULL THEN
                RAISE EXCEPTION 'Cannot attach structured terms to an existing legacy version';
            END IF;
            RETURN NEW;
          END $$;
        CREATE TRIGGER protect_structured_bank_plan_offer_before_update
          BEFORE UPDATE ON bank_loan_plan_versions FOR EACH ROW EXECUTE FUNCTION protect_structured_bank_plan_offer();
        CREATE FUNCTION protect_structured_bank_plan_organization() RETURNS trigger LANGUAGE plpgsql AS $$
          DECLARE details jsonb;
          BEGIN
            IF TG_OP='INSERT' THEN
              SELECT "StructuredDetailsJson"::jsonb INTO details FROM bank_loan_plan_versions WHERE "Id"=NEW."PlanVersionId";
              IF details IS NOT NULL AND NOT ((details->'organizationIds') ? NEW."OrganizationId"::text) THEN
                RAISE EXCEPTION 'Organization is not part of this structured offer';
              END IF;
              RETURN NEW;
            END IF;
            SELECT "StructuredDetailsJson"::jsonb INTO details FROM bank_loan_plan_versions WHERE "Id"=OLD."PlanVersionId";
            IF details IS NOT NULL THEN RAISE EXCEPTION 'Structured offer organization scope is immutable'; END IF;
            IF TG_OP='DELETE' THEN RETURN OLD; END IF;
            SELECT "StructuredDetailsJson"::jsonb INTO details FROM bank_loan_plan_versions WHERE "Id"=NEW."PlanVersionId";
            IF details IS NOT NULL THEN RAISE EXCEPTION 'Cannot change organization scope through legacy update'; END IF;
            RETURN NEW;
          END $$;
        CREATE TRIGGER protect_structured_bank_plan_organization_before_write
          BEFORE INSERT OR UPDATE OR DELETE ON bank_loan_plan_organizations
          FOR EACH ROW EXECUTE FUNCTION protect_structured_bank_plan_organization();
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM bank_loan_plan_versions WHERE "StructuredDetailsJson" IS NOT NULL) THEN
            RAISE EXCEPTION 'Cannot remove structured plan offer history';
          END IF;
        END $$;
        DROP TRIGGER protect_structured_bank_plan_organization_before_write ON bank_loan_plan_organizations;
        DROP FUNCTION protect_structured_bank_plan_organization();
        DROP TRIGGER protect_structured_bank_plan_offer_before_update ON bank_loan_plan_versions;
        DROP FUNCTION protect_structured_bank_plan_offer();
        ALTER TABLE bank_loan_plan_versions DROP COLUMN "StructuredDetailsJson";
        """);
}
