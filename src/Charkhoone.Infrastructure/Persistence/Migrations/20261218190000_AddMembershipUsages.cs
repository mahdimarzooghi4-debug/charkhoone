using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218190000_AddMembershipUsages")]
public sealed class AddMembershipUsages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE membership_usages (
            "Id" uuid PRIMARY KEY,
            "PurchaseId" uuid NOT NULL REFERENCES membership_purchase_snapshots("Id") ON DELETE RESTRICT,
            "ApplicationId" uuid NOT NULL UNIQUE REFERENCES credit_applications("Id") ON DELETE RESTRICT,
            "ContractId" uuid NOT NULL UNIQUE REFERENCES lease_contracts("Id") ON DELETE RESTRICT,
            "AllocationId" uuid NOT NULL UNIQUE REFERENCES funding_allocations("Id") ON DELETE RESTRICT,
            "TenantUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "Slot" integer NOT NULL CHECK ("Slot" BETWEEN 1 AND 100),
            "ApprovedLoanRial" numeric NOT NULL CHECK ("ApprovedLoanRial">0 AND "ApprovedLoanRial"=trunc("ApprovedLoanRial") AND "ApprovedLoanRial"::text NOT IN ('NaN','Infinity','-Infinity')),
            "UsedAtUtc" timestamptz NOT NULL,
            UNIQUE ("PurchaseId","Slot")
        );
        CREATE TRIGGER membership_usages_immutable BEFORE UPDATE OR DELETE ON membership_usages
        FOR EACH ROW EXECUTE FUNCTION charkhoone_reject_posted_ledger_mutation();
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $guard$ BEGIN
            IF EXISTS (SELECT 1 FROM membership_usages) THEN
                RAISE EXCEPTION 'Export and review membership usage history before rollback';
            END IF;
        END; $guard$;
        DROP TABLE membership_usages;
        """);
}
