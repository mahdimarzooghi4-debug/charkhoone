using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227173000_AddOrganizationCanonicalSelectionBinding")]
public sealed class AddOrganizationCanonicalSelectionBinding : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE public.organization_case_plan_consents ADD COLUMN "BoundAtUtc" timestamptz;
        ALTER TABLE public.organization_case_plan_consents ADD CONSTRAINT ck_org_case_canonical_binding
          CHECK ("BoundAtUtc" IS NULL OR ("BoundAtUtc">="ConsentedAtUtc" AND "WithdrawnAtUtc" IS NULL));
        CREATE FUNCTION public.validate_org_case_canonical_selection() RETURNS trigger LANGUAGE plpgsql
          AS $binding$ BEGIN
            IF TG_OP='INSERT' THEN
              IF NEW."BoundAtUtc" IS NOT NULL THEN RAISE EXCEPTION 'Canonical organization selection requires a separate binding'; END IF;
              RETURN NEW;
            END IF;
            IF TG_OP='DELETE' THEN
              RAISE EXCEPTION 'Organization selection consent history cannot be deleted';
            END IF;
            IF OLD."BoundAtUtc" IS NOT NULL OR OLD."WithdrawnAtUtc" IS NOT NULL THEN
              RAISE EXCEPTION 'Final organization selection consent is immutable';
            END IF;
            IF to_jsonb(NEW)-'BoundAtUtc'-'WithdrawnAtUtc' <> to_jsonb(OLD)-'BoundAtUtc'-'WithdrawnAtUtc' THEN
              RAISE EXCEPTION 'Organization selection terms are immutable';
            END IF;
            IF NEW."BoundAtUtc" IS NOT NULL THEN
              IF NOT EXISTS (
                SELECT 1 FROM public.credit_applications a
                JOIN public.bank_loan_plan_versions p ON p."Id"=NEW."PlanVersionId"
                  AND p."PlanId"=a."BankLoanPlanId" AND p."Version"=a."BankLoanPlanVersion"
                JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id" AND b."PlanVersionId"=p."Id"
                JOIN public.organization_plan_acceptances x ON x."Id"=NEW."AcceptanceId"
                  AND x."OrganizationId"=NEW."OrganizationId" AND x."PlanVersionId"=p."Id"
                  AND x."OrganizationShareBps"=NEW."OrganizationShareBps" AND x."RevokedAtUtc" IS NULL
                JOIN public.bank_loan_plan_organizations o ON o."PlanVersionId"=p."Id" AND o."OrganizationId"=NEW."OrganizationId"
                JOIN public.organization_beneficiary_roster r ON r."Id"=NEW."RosterId" AND r."OrganizationId"=o."OrganizationId"
                  AND r."RevokedAtUtc" IS NULL AND r."MobileDigest" IS NOT NULL
                JOIN public.organization_beneficiary_account_consents ac ON ac."Id"=NEW."AccountConsentId" AND ac."RosterId"=r."Id"
                  AND ac."UserId"=NEW."ApplicantUserId" AND ac."RevokedAtUtc" IS NULL AND ac."VerifiedUntilUtc">NEW."BoundAtUtc"
                JOIN public.central_bank_brokerage_relationships rel ON rel."Id"=b."RelationshipId" AND rel."RevokedAtUtc" IS NULL
                JOIN public.brokerage_partners bp ON bp."Id"=b."BrokerageId" AND bp."IsActive"
                WHERE a."Id"=NEW."ApplicationId" AND a."ApplicantUserId"=NEW."ApplicantUserId"
                  AND a."Status"='PropertyContractPending' AND p."Status"='Published' AND p."Scope"='Organizational'
                  AND p."StructuredDetailsJson" IS NOT NULL AND b."AcceptedAtUtc"=NEW."BoundAtUtc"
              ) THEN RAISE EXCEPTION 'Canonical organization selection lacks exact active evidence'; END IF;
            END IF;
            RETURN NEW;
          END; $binding$;
        CREATE TRIGGER organization_case_canonical_selection_exact BEFORE INSERT OR UPDATE OR DELETE
          ON public.organization_case_plan_consents FOR EACH ROW EXECUTE FUNCTION public.validate_org_case_canonical_selection();
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.organization_case_plan_consents WHERE "BoundAtUtc" IS NOT NULL)
          THEN RAISE EXCEPTION 'Cannot remove canonical organization selection history'; END IF; END $$;
        DROP TRIGGER organization_case_canonical_selection_exact ON public.organization_case_plan_consents;
        DROP FUNCTION public.validate_org_case_canonical_selection();
        ALTER TABLE public.organization_case_plan_consents DROP CONSTRAINT ck_org_case_canonical_binding;
        ALTER TABLE public.organization_case_plan_consents DROP COLUMN "BoundAtUtc";
        """);
}
