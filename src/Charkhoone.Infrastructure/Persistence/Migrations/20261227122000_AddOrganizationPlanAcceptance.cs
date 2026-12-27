using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227122000_AddOrganizationPlanAcceptance")]
public sealed class AddOrganizationPlanAcceptance : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.organization_plan_acceptance_grants (
            "NominationId" uuid PRIMARY KEY REFERENCES public.central_organization_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" varchar(256) NOT NULL CHECK(length("Subject")>0),
            "AuthorizedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL))
        );
        CREATE TABLE public.organization_plan_acceptances (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES public.central_organization_directory("Id") ON DELETE RESTRICT,
            "PlanVersionId" uuid NOT NULL REFERENCES public.bank_loan_plan_versions("Id") ON DELETE RESTRICT,
            "OrganizationShareBps" int NOT NULL CHECK ("OrganizationShareBps" BETWEEN 0 AND 10000),
            "AcceptedNominationId" uuid NOT NULL REFERENCES public.central_organization_manager_nominations("Id") ON DELETE RESTRICT,
            "AcceptedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "AcceptedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL))
        );
        CREATE UNIQUE INDEX ix_organization_plan_acceptance_active ON public.organization_plan_acceptances ("OrganizationId","PlanVersionId") WHERE "RevokedAtUtc" IS NULL;
        CREATE INDEX ix_organization_plan_acceptance_history ON public.organization_plan_acceptances ("OrganizationId","PlanVersionId","AcceptedAtUtc");
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM public.organization_plan_acceptances) OR EXISTS (SELECT 1 FROM public.organization_plan_acceptance_grants) THEN
                RAISE EXCEPTION 'Cannot remove organization plan acceptance history';
            END IF;
        END $$;
        DROP TABLE public.organization_plan_acceptances;
        DROP TABLE public.organization_plan_acceptance_grants;
        """);
}
