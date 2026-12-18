using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218160000_AddPartnerRevenueAgreements")]
public sealed class AddPartnerRevenueAgreements : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE partner_revenue_agreements (
            "Id" uuid PRIMARY KEY,
            "BankDirectoryId" uuid REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "BrokerageId" uuid REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "ContractReference" varchar(120) NOT NULL CHECK (btrim("ContractReference") <> ''),
            "RatePercent" numeric(7,4) NOT NULL CHECK ("RatePercent" BETWEEN 0 AND 100),
            "StartsOn" date NOT NULL,
            "EndsOn" date,
            "RecordedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "RecordedAtUtc" timestamptz NOT NULL,
            CHECK (("BankDirectoryId" IS NULL) <> ("BrokerageId" IS NULL)),
            CHECK ("EndsOn" IS NULL OR "EndsOn" >= "StartsOn"),
            UNIQUE ("BankDirectoryId","ContractReference"),
            UNIQUE ("BrokerageId","ContractReference")
        );
        CREATE FUNCTION charkhoone_reject_revenue_agreement_mutation() RETURNS trigger LANGUAGE plpgsql AS $agreement_guard$
        BEGIN
            RAISE EXCEPTION 'Registered revenue agreement is immutable; record a signed amendment instead' USING ERRCODE = '55000';
        END;
        $agreement_guard$;
        CREATE TRIGGER partner_revenue_agreements_immutable BEFORE UPDATE OR DELETE ON partner_revenue_agreements
        FOR EACH ROW EXECUTE FUNCTION charkhoone_reject_revenue_agreement_mutation();
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM partner_revenue_agreements) THEN
            RAISE EXCEPTION 'Export and review partner revenue agreements before rollback';
          END IF;
        END; $$;
        DROP TABLE partner_revenue_agreements;
        DROP FUNCTION charkhoone_reject_revenue_agreement_mutation();
        """);
}
