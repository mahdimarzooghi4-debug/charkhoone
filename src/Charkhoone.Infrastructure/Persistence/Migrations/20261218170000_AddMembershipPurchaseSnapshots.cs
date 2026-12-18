using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218170000_AddMembershipPurchaseSnapshots")]
public sealed class AddMembershipPurchaseSnapshots : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE membership_purchase_snapshots (
            "Id" uuid PRIMARY KEY,
            "TenantUserId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "PlanId" uuid NOT NULL REFERENCES membership_plan_catalog("Id") ON DELETE RESTRICT,
            "PlanRevision" integer NOT NULL CHECK ("PlanRevision">0),
            "Name" varchar(120) NOT NULL,
            "Uses" integer NOT NULL CHECK ("Uses" BETWEEN 1 AND 100),
            "CapRial" numeric(18,0) NOT NULL CHECK ("CapRial">0),
            "FeeRial" numeric(18,0) NOT NULL CHECK ("FeeRial">=0),
            "CapturedAtUtc" timestamptz NOT NULL
        );
        CREATE TRIGGER membership_purchase_snapshots_immutable BEFORE UPDATE OR DELETE ON membership_purchase_snapshots
        FOR EACH ROW EXECUTE FUNCTION charkhoone_reject_posted_ledger_mutation();
        CREATE UNIQUE INDEX "UX_membership_revenue_purchase" ON journal_entries ("ReferenceId")
        WHERE "ReferenceType"='MembershipRevenueReceipt';
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $guard$ BEGIN
            IF EXISTS (SELECT 1 FROM membership_purchase_snapshots) THEN
                RAISE EXCEPTION 'Export and review membership purchase snapshots before rollback';
            END IF;
        END; $guard$;
        DROP INDEX "UX_membership_revenue_purchase";
        DROP TABLE membership_purchase_snapshots;
        """);
}
