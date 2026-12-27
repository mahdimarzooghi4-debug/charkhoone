using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227141000_AddBeneficiaryDisplayNames")]
public sealed class AddBeneficiaryDisplayNames : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE organization_beneficiary_roster ADD COLUMN "FirstName" varchar(80), ADD COLUMN "LastName" varchar(80);
        ALTER TABLE organization_beneficiary_roster ADD CONSTRAINT ck_beneficiary_display_names CHECK (
          ("FirstName" IS NULL AND "LastName" IS NULL) OR
          ("FirstName" IS NOT NULL AND "LastName" IS NOT NULL AND length(btrim("FirstName")) BETWEEN 1 AND 80 AND length(btrim("LastName")) BETWEEN 1 AND 80));
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM organization_beneficiary_roster WHERE "FirstName" IS NOT NULL OR "LastName" IS NOT NULL)
          THEN RAISE EXCEPTION 'Cannot remove beneficiary display name evidence'; END IF; END $$;
        ALTER TABLE organization_beneficiary_roster DROP CONSTRAINT ck_beneficiary_display_names,
          DROP COLUMN "FirstName", DROP COLUMN "LastName";
        """);
}
