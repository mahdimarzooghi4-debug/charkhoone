using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218180000_AddRevenueReversalGuard")]
public sealed class AddRevenueReversalGuard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE UNIQUE INDEX "UX_full_revenue_reversal_original" ON journal_entries ("ReversalOfJournalEntryId")
        WHERE "ReferenceType"='RevenueReceiptReversal';
        ALTER TABLE journal_entries ADD CONSTRAINT "CK_full_revenue_reversal_reference"
        CHECK ("ReferenceType"<>'RevenueReceiptReversal' OR "ReversalOfJournalEntryId" IS NOT NULL);
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $guard$ BEGIN
            IF EXISTS (SELECT 1 FROM journal_entries WHERE "ReferenceType"='RevenueReceiptReversal') THEN
                RAISE EXCEPTION 'Export and review posted revenue reversals before rollback';
            END IF;
        END; $guard$;
        ALTER TABLE journal_entries DROP CONSTRAINT "CK_full_revenue_reversal_reference";
        DROP INDEX "UX_full_revenue_reversal_original";
        """);
}
