using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261225210000_AddCustomerIntakeSummary")]
public sealed class AddCustomerIntakeSummary : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
      CREATE TABLE public.customer_intake_summaries (
        application_id uuid PRIMARY KEY REFERENCES public.credit_applications("Id") ON DELETE RESTRICT,
        user_id uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
        revision uuid NOT NULL,
        ciphertext bytea NOT NULL CHECK(octet_length(ciphertext) BETWEEN 30 AND 32768),
        confirmed_at timestamptz NOT NULL,
        bank_consent_revision text CHECK(bank_consent_revision IS NULL OR length(bank_consent_revision)=64),
        bank_consent_at timestamptz,
        CHECK ((bank_consent_revision IS NULL) = (bank_consent_at IS NULL))
      );
      """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
      DO $guard$ BEGIN
        IF EXISTS(SELECT 1 FROM public.customer_intake_summaries) THEN
          RAISE EXCEPTION 'Review and securely export confirmed intake summaries before rollback';
        END IF;
      END; $guard$;
      DROP TABLE public.customer_intake_summaries;
      """);
}
