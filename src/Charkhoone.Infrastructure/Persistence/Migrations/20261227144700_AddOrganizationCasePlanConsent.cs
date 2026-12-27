using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227144700_AddOrganizationCasePlanConsent")]
public sealed class AddOrganizationCasePlanConsent:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE public.organization_plan_acceptances ADD CONSTRAINT uq_org_acceptance_snapshot
          UNIQUE ("Id","OrganizationId","PlanVersionId","OrganizationShareBps");
        ALTER TABLE public.organization_beneficiary_account_consents ADD CONSTRAINT uq_org_account_consent_identity
          UNIQUE ("Id","RosterId","UserId");
        ALTER TABLE public.organization_beneficiary_roster ADD CONSTRAINT uq_org_roster_scope
          UNIQUE ("Id","OrganizationId");
        ALTER TABLE public.credit_applications ADD CONSTRAINT uq_org_case_application_owner
          UNIQUE ("Id","ApplicantUserId");

        CREATE TABLE public.organization_case_plan_consents (
          "Id" uuid PRIMARY KEY,
          "ApplicationId" uuid NOT NULL,
          "ApplicantUserId" uuid NOT NULL,
          "OrganizationId" uuid NOT NULL REFERENCES public.central_organization_directory("Id") ON DELETE RESTRICT,
          "PlanVersionId" uuid NOT NULL REFERENCES public.bank_loan_plan_versions("Id") ON DELETE RESTRICT,
          "AcceptanceId" uuid NOT NULL,
          "AccountConsentId" uuid NOT NULL,
          "RosterId" uuid NOT NULL,
          "OrganizationShareBps" int NOT NULL CHECK ("OrganizationShareBps" BETWEEN 0 AND 10000),
          "TenantShareBps" int NOT NULL CHECK ("TenantShareBps" BETWEEN 0 AND 10000),
          "ConsentedAtUtc" timestamptz NOT NULL,
          "WithdrawnAtUtc" timestamptz,
          CHECK ("OrganizationShareBps"+"TenantShareBps"=10000),
          CHECK ("WithdrawnAtUtc" IS NULL OR "WithdrawnAtUtc">="ConsentedAtUtc"),
          FOREIGN KEY ("ApplicationId","ApplicantUserId")
            REFERENCES public.credit_applications("Id","ApplicantUserId") ON DELETE RESTRICT,
          FOREIGN KEY ("AcceptanceId","OrganizationId","PlanVersionId","OrganizationShareBps")
            REFERENCES public.organization_plan_acceptances("Id","OrganizationId","PlanVersionId","OrganizationShareBps") ON DELETE RESTRICT,
          FOREIGN KEY ("AccountConsentId","RosterId","ApplicantUserId")
            REFERENCES public.organization_beneficiary_account_consents("Id","RosterId","UserId") ON DELETE RESTRICT,
          FOREIGN KEY ("RosterId","OrganizationId")
            REFERENCES public.organization_beneficiary_roster("Id","OrganizationId") ON DELETE RESTRICT
        );
        CREATE UNIQUE INDEX uq_org_case_plan_consent_active ON public.organization_case_plan_consents("ApplicationId") WHERE "WithdrawnAtUtc" IS NULL;
        CREATE INDEX ix_org_case_plan_consent_scope ON public.organization_case_plan_consents("OrganizationId","ConsentedAtUtc","Id");
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.organization_case_plan_consents)
          THEN RAISE EXCEPTION 'Cannot remove accepted organization case plan consent history'; END IF; END $$;
        DROP TABLE public.organization_case_plan_consents;
        ALTER TABLE public.credit_applications DROP CONSTRAINT uq_org_case_application_owner;
        ALTER TABLE public.organization_beneficiary_roster DROP CONSTRAINT uq_org_roster_scope;
        ALTER TABLE public.organization_beneficiary_account_consents DROP CONSTRAINT uq_org_account_consent_identity;
        ALTER TABLE public.organization_plan_acceptances DROP CONSTRAINT uq_org_acceptance_snapshot;
        """);
}
