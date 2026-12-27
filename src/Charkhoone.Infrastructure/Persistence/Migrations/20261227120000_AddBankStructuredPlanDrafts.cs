using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227120000_AddBankStructuredPlanDrafts")]
public sealed class AddBankStructuredPlanDrafts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE central_bank_plan_drafts ADD COLUMN "DetailsJson" text;
        ALTER TABLE central_bank_plan_drafts ADD CONSTRAINT ck_bank_plan_draft_details
          CHECK ("DetailsJson" IS NULL OR (length("DetailsJson") <= 8192 AND jsonb_typeof("DetailsJson"::jsonb)='object'));
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM central_bank_plan_drafts WHERE "DetailsJson" IS NOT NULL) THEN
            RAISE EXCEPTION 'Cannot remove structured plan draft history';
          END IF;
        END $$;
        ALTER TABLE central_bank_plan_drafts DROP COLUMN "DetailsJson";
        """);
}
