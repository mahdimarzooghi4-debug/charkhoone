using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227140000_AddScopedBrokerageStaffProvisioning")]
public sealed class AddScopedBrokerageStaffProvisioning : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE central_account_provisioning DROP CONSTRAINT ck_central_account_provisioning_category;
        ALTER TABLE central_account_provisioning DROP CONSTRAINT ck_central_account_staff_display;
        ALTER TABLE central_account_provisioning ADD CONSTRAINT ck_central_account_provisioning_category CHECK (
            ("Category"='internal-staff' AND num_nonnulls("BankId","OrganizationId","BrokerageId")=0)
            OR ("Category" IN ('bank-manager','bank-staff') AND "BankId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category" IN ('organization-manager','organization-staff') AND "OrganizationId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category" IN ('brokerage-manager','brokerage-staff') AND "BrokerageId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1));
        ALTER TABLE central_account_provisioning ADD CONSTRAINT ck_central_account_staff_display CHECK (
            (("Category" IN ('bank-staff','organization-staff','brokerage-staff'))=("StaffDisplayName" IS NOT NULL))
            AND ("StaffDisplayName" IS NULL OR length(btrim("StaffDisplayName")) BETWEEN 2 AND 120));
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN IF EXISTS (SELECT 1 FROM central_account_provisioning WHERE "Category"='brokerage-staff') THEN
          RAISE EXCEPTION 'Cannot remove scoped brokerage staff provisioning history'; END IF; END $$;
        ALTER TABLE central_account_provisioning DROP CONSTRAINT ck_central_account_provisioning_category;
        ALTER TABLE central_account_provisioning DROP CONSTRAINT ck_central_account_staff_display;
        ALTER TABLE central_account_provisioning ADD CONSTRAINT ck_central_account_provisioning_category CHECK (
            ("Category"='internal-staff' AND num_nonnulls("BankId","OrganizationId","BrokerageId")=0)
            OR ("Category" IN ('bank-manager','bank-staff') AND "BankId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category" IN ('organization-manager','organization-staff') AND "OrganizationId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category"='brokerage-manager' AND "BrokerageId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1));
        ALTER TABLE central_account_provisioning ADD CONSTRAINT ck_central_account_staff_display CHECK (
            (("Category" IN ('bank-staff','organization-staff'))=("StaffDisplayName" IS NOT NULL))
            AND ("StaffDisplayName" IS NULL OR length(btrim("StaffDisplayName")) BETWEEN 2 AND 120));
        """);
}
