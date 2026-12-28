using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261228112000_AddOrganizationMemberPlanAssignments")]
public sealed class AddOrganizationMemberPlanAssignments:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE public.organization_plan_acceptances ADD COLUMN "RosterId" uuid NULL;
      ALTER TABLE public.organization_plan_acceptances ADD CONSTRAINT fk_plan_member_scope FOREIGN KEY ("RosterId","OrganizationId")
         REFERENCES public.organization_beneficiary_roster("Id","OrganizationId") ON DELETE RESTRICT;
      DROP INDEX public.ix_organization_plan_acceptance_active;
      CREATE UNIQUE INDEX ix_organization_plan_acceptance_active ON public.organization_plan_acceptances ("OrganizationId","PlanVersionId") WHERE "RosterId" IS NULL AND "RevokedAtUtc" IS NULL;
      CREATE UNIQUE INDEX ix_member_plan_acceptance_active ON public.organization_plan_acceptances ("OrganizationId","RosterId","PlanVersionId") WHERE "RosterId" IS NOT NULL AND "RevokedAtUtc" IS NULL;
      CREATE FUNCTION public.guard_member_plan_acceptance() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
      BEGIN
        IF TG_OP='UPDATE' AND NEW."RosterId" IS DISTINCT FROM OLD."RosterId" THEN RAISE EXCEPTION 'Member assignment is immutable' USING ERRCODE='23514'; END IF;
        IF TG_OP='INSERT' AND NEW."RosterId" IS NOT NULL AND NOT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster r WHERE r."Id"=NEW."RosterId" AND r."OrganizationId"=NEW."OrganizationId" AND r."RevokedAtUtc" IS NULL) THEN
          RAISE EXCEPTION 'Member assignment must target an active exact member' USING ERRCODE='23514';
        END IF; RETURN NEW;
      END;$g$;
      CREATE TRIGGER member_plan_acceptance_guard BEFORE INSERT OR UPDATE OF "RosterId" ON public.organization_plan_acceptances FOR EACH ROW EXECUTE FUNCTION public.guard_member_plan_acceptance();
      CREATE FUNCTION public.guard_member_case_consent() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $g$
      BEGIN
        IF EXISTS(SELECT 1 FROM public.organization_plan_acceptances a WHERE a."Id"=NEW."AcceptanceId" AND a."RosterId" IS NOT NULL AND a."RosterId"<>NEW."RosterId") THEN
          RAISE EXCEPTION 'Consent belongs to another member' USING ERRCODE='23514';
        END IF; RETURN NEW;
      END;$g$;
      CREATE TRIGGER member_case_consent_guard BEFORE INSERT OR UPDATE OF "AcceptanceId","RosterId" ON public.organization_case_plan_consents FOR EACH ROW EXECUTE FUNCTION public.guard_member_case_consent();
      REVOKE ALL ON FUNCTION public.guard_member_plan_acceptance(),public.guard_member_case_consent() FROM PUBLIC;
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.organization_plan_acceptances WHERE "RosterId" IS NOT NULL) THEN RAISE EXCEPTION 'Cannot remove member acceptance history'; END IF; END $$;
      DROP TRIGGER member_case_consent_guard ON public.organization_case_plan_consents; DROP FUNCTION public.guard_member_case_consent();
      DROP TRIGGER member_plan_acceptance_guard ON public.organization_plan_acceptances; DROP FUNCTION public.guard_member_plan_acceptance();
      DROP INDEX public.ix_member_plan_acceptance_active; DROP INDEX public.ix_organization_plan_acceptance_active;
      CREATE UNIQUE INDEX ix_organization_plan_acceptance_active ON public.organization_plan_acceptances ("OrganizationId","PlanVersionId") WHERE "RevokedAtUtc" IS NULL;
      ALTER TABLE public.organization_plan_acceptances DROP COLUMN "RosterId";
      """);
}
