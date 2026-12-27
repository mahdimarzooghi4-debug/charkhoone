using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227142000_AddBeneficiaryMobileBinding")]
public sealed class AddBeneficiaryMobileBinding : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE organization_beneficiary_roster ADD COLUMN "MobileDigest" bytea, ADD COLUMN "MobileLastFour" char(4);
        ALTER TABLE organization_beneficiary_roster ADD CONSTRAINT ck_beneficiary_mobile_binding CHECK (
          ("MobileDigest" IS NULL AND "MobileLastFour" IS NULL) OR
          ("MobileDigest" IS NOT NULL AND octet_length("MobileDigest")=32 AND "MobileLastFour" IS NOT NULL AND "MobileLastFour" ~ '^[0-9]{4}$'));
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM organization_beneficiary_roster WHERE "MobileDigest" IS NOT NULL)
          THEN RAISE EXCEPTION 'Cannot remove beneficiary mobile binding evidence'; END IF; END $$;
        ALTER TABLE organization_beneficiary_roster DROP CONSTRAINT ck_beneficiary_mobile_binding,
          DROP COLUMN "MobileDigest", DROP COLUMN "MobileLastFour";
        """);
}
