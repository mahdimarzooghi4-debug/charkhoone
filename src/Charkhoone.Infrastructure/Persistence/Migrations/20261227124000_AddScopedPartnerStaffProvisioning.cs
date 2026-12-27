using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227124000_AddScopedPartnerStaffProvisioning")]
public sealed class AddScopedPartnerStaffProvisioning : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ DECLARE n text; BEGIN
            SELECT conname INTO STRICT n FROM pg_constraint WHERE conrelid='central_account_provisioning'::regclass
                AND contype='c' AND pg_get_constraintdef(oid) LIKE '%Category%';
            EXECUTE format('ALTER TABLE central_account_provisioning DROP CONSTRAINT %I',n);
        END $$;
        ALTER TABLE central_account_provisioning ADD COLUMN "StaffDisplayName" varchar(120);
        ALTER TABLE central_account_provisioning ADD CONSTRAINT ck_central_account_provisioning_category CHECK (
            ("Category"='internal-staff' AND num_nonnulls("BankId","OrganizationId","BrokerageId")=0)
            OR ("Category" IN ('bank-manager','bank-staff') AND "BankId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category" IN ('organization-manager','organization-staff') AND "OrganizationId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category"='brokerage-manager' AND "BrokerageId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1));
        ALTER TABLE central_account_provisioning ADD CONSTRAINT ck_central_account_staff_display CHECK (
            (("Category" IN ('bank-staff','organization-staff'))=("StaffDisplayName" IS NOT NULL))
            AND ("StaffDisplayName" IS NULL OR length(btrim("StaffDisplayName")) BETWEEN 2 AND 120));
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN IF EXISTS (SELECT 1 FROM central_account_provisioning WHERE "Category" IN ('bank-staff','organization-staff')) THEN
          RAISE EXCEPTION 'Cannot remove scoped partner staff provisioning evidence'; END IF; END $$;
        ALTER TABLE central_account_provisioning DROP CONSTRAINT ck_central_account_staff_display;
        ALTER TABLE central_account_provisioning DROP CONSTRAINT ck_central_account_provisioning_category;
        ALTER TABLE central_account_provisioning DROP COLUMN "StaffDisplayName";
        ALTER TABLE central_account_provisioning ADD CHECK (
            ("Category"='internal-staff' AND num_nonnulls("BankId","OrganizationId","BrokerageId")=0)
            OR ("Category"='bank-manager' AND "BankId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category"='organization-manager' AND "OrganizationId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1)
            OR ("Category"='brokerage-manager' AND "BrokerageId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId")=1));
        """);
}
