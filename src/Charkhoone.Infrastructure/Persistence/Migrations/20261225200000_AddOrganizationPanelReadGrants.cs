using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261225200000_AddOrganizationPanelReadGrants")]
public sealed class AddOrganizationPanelReadGrants : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE public.central_organization_read_grants (
        "NominationId" uuid PRIMARY KEY REFERENCES public.central_organization_manager_nominations("Id") ON DELETE RESTRICT,
        "Subject" varchar(256) NOT NULL CHECK(length("Subject")>0),
        "AuthorizedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
        "AuthorizedAtUtc" timestamptz NOT NULL,
        "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
        "RevokedAtUtc" timestamptz,
        CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
      );
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.central_organization_read_grants) THEN RAISE EXCEPTION 'Cannot remove organization grant history'; END IF; END $$;
      DROP TABLE public.central_organization_read_grants;
      """);
}
