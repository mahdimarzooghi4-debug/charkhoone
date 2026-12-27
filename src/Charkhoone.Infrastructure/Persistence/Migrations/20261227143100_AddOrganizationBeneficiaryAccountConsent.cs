using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227143100_AddOrganizationBeneficiaryAccountConsent")]
public sealed class AddOrganizationBeneficiaryAccountConsent:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.organization_beneficiary_account_consents (
          "Id" uuid PRIMARY KEY,
          "RosterId" uuid NOT NULL REFERENCES public.organization_beneficiary_roster("Id") ON DELETE RESTRICT,
          "UserId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
          "ProfileUpdatedAtUtc" timestamptz NOT NULL,
          "VerifiedUntilUtc" timestamptz NOT NULL,
          "ConsentedAtUtc" timestamptz NOT NULL,
          "RevokedAtUtc" timestamptz NULL,
          CONSTRAINT ck_beneficiary_consent_dates CHECK ("VerifiedUntilUtc">"ConsentedAtUtc" AND ("RevokedAtUtc" IS NULL OR "RevokedAtUtc">="ConsentedAtUtc"))
        );
        CREATE UNIQUE INDEX uq_beneficiary_consent_active ON public.organization_beneficiary_account_consents("RosterId") WHERE "RevokedAtUtc" IS NULL;
        CREATE INDEX ix_beneficiary_consent_user ON public.organization_beneficiary_account_consents("UserId","ConsentedAtUtc");
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.organization_beneficiary_account_consents)
          THEN RAISE EXCEPTION 'Cannot remove beneficiary account consent history'; END IF; END $$;
        DROP TABLE public.organization_beneficiary_account_consents;
        """);
}
