using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227121000_AddOrganizationBeneficiaryRoster")]
public sealed class AddOrganizationBeneficiaryRoster : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.organization_beneficiary_roster_key (
            singleton boolean PRIMARY KEY CHECK(singleton),
            "KeyFingerprint" bytea NOT NULL CHECK(octet_length("KeyFingerprint")=32)
        );
        CREATE TABLE public.central_organization_beneficiary_grants (
            "NominationId" uuid PRIMARY KEY REFERENCES public.central_organization_manager_nominations("Id") ON DELETE RESTRICT,
            "Subject" varchar(256) NOT NULL CHECK(length("Subject")>0),
            "AuthorizedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        CREATE TABLE public.organization_beneficiary_roster (
            "Id" uuid PRIMARY KEY,
            "OrganizationId" uuid NOT NULL REFERENCES public.central_organization_directory("Id") ON DELETE RESTRICT,
            "NationalDigest" bytea NOT NULL CHECK(octet_length("NationalDigest")=32),
            "LastFour" char(4) NOT NULL CHECK("LastFour" ~ '^[0-9]{4}$'),
            "AddedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "AddedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        CREATE UNIQUE INDEX ux_organization_beneficiary_active
          ON public.organization_beneficiary_roster ("OrganizationId","NationalDigest") WHERE "RevokedAtUtc" IS NULL;
        CREATE INDEX ix_organization_beneficiary_identity
          ON public.organization_beneficiary_roster ("NationalDigest","OrganizationId") WHERE "RevokedAtUtc" IS NULL;
        CREATE INDEX ix_organization_beneficiary_page
          ON public.organization_beneficiary_roster ("OrganizationId","AddedAtUtc" DESC,"Id") WHERE "RevokedAtUtc" IS NULL;
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM public.organization_beneficiary_roster)
                OR EXISTS (SELECT 1 FROM public.central_organization_beneficiary_grants)
                OR EXISTS (SELECT 1 FROM public.organization_beneficiary_roster_key) THEN
                RAISE EXCEPTION 'Cannot remove beneficiary roster or grant history';
            END IF;
        END $$;
        DROP TABLE public.organization_beneficiary_roster;
        DROP TABLE public.central_organization_beneficiary_grants;
        DROP TABLE public.organization_beneficiary_roster_key;
        """);
}
