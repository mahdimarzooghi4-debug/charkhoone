using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227131000_AddOrganizationPaymentEvidence")]
public sealed class AddOrganizationPaymentEvidence : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.organization_payment_evidence_grants (
            "NominationId" uuid PRIMARY KEY REFERENCES public.central_organization_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" varchar(256) NOT NULL CHECK(length("Subject")>0),
            "AuthorizedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL))
        );
        CREATE TABLE public.organization_payment_evidence_submissions (
            "EvidenceId" uuid PRIMARY KEY REFERENCES public.manual_payment_evidence("Id") ON DELETE RESTRICT,
            "OrganizationId" uuid NOT NULL REFERENCES public.central_organization_directory("Id") ON DELETE RESTRICT,
            "NominationId" uuid NOT NULL REFERENCES public.central_organization_manager_nominations("Id") ON DELETE RESTRICT
        );
        CREATE INDEX ix_org_payment_evidence_organization ON public.organization_payment_evidence_submissions ("OrganizationId","EvidenceId");
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM public.organization_payment_evidence_submissions) OR EXISTS (SELECT 1 FROM public.organization_payment_evidence_grants) THEN
                RAISE EXCEPTION 'Cannot remove organization payment evidence or grant history';
            END IF;
        END $$;
        DROP TABLE public.organization_payment_evidence_submissions;
        DROP TABLE public.organization_payment_evidence_grants;
        """);
}
