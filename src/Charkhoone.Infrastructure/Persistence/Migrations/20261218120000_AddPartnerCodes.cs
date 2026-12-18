using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261218120000_AddPartnerCodes")]
public sealed class AddPartnerCodes : Migration
{
    // The existing UUID and bank/provider keys are never rewritten.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SEQUENCE central_bank_partner_code_seq AS integer MINVALUE 1000001 MAXVALUE 1999999 START WITH 1000001 NO CYCLE;
        CREATE SEQUENCE central_brokerage_partner_code_seq AS integer MINVALUE 2000001 MAXVALUE 2999999 START WITH 2000001 NO CYCLE;
        CREATE SEQUENCE central_organization_partner_code_seq AS integer MINVALUE 3000001 MAXVALUE 3999999 START WITH 3000001 NO CYCLE;

        ALTER TABLE central_bank_directory ADD COLUMN "PartnerCode" integer;
        ALTER TABLE brokerage_partners ADD COLUMN "PartnerCode" integer;
        ALTER TABLE central_organization_directory ADD COLUMN "PartnerCode" integer;

        -- Deterministic UUID order for already registered partners; no joins or identity changes.
        DO $backfill$
        DECLARE target uuid;
        BEGIN
            FOR target IN SELECT "Id" FROM central_bank_directory ORDER BY "Id" LOOP
                UPDATE central_bank_directory SET "PartnerCode" = nextval('central_bank_partner_code_seq') WHERE "Id" = target;
            END LOOP;
            FOR target IN SELECT "Id" FROM brokerage_partners ORDER BY "Id" LOOP
                UPDATE brokerage_partners SET "PartnerCode" = nextval('central_brokerage_partner_code_seq') WHERE "Id" = target;
            END LOOP;
            FOR target IN SELECT "Id" FROM central_organization_directory ORDER BY "Id" LOOP
                UPDATE central_organization_directory SET "PartnerCode" = nextval('central_organization_partner_code_seq') WHERE "Id" = target;
            END LOOP;
        END; $backfill$;

        ALTER TABLE central_bank_directory ALTER COLUMN "PartnerCode" SET DEFAULT nextval('central_bank_partner_code_seq'), ALTER COLUMN "PartnerCode" SET NOT NULL,
            ADD CONSTRAINT ck_bank_partner_code CHECK ("PartnerCode" BETWEEN 1000001 AND 1999999), ADD CONSTRAINT uq_bank_partner_code UNIQUE ("PartnerCode");
        ALTER TABLE brokerage_partners ALTER COLUMN "PartnerCode" SET DEFAULT nextval('central_brokerage_partner_code_seq'), ALTER COLUMN "PartnerCode" SET NOT NULL,
            ADD CONSTRAINT ck_brokerage_partner_code CHECK ("PartnerCode" BETWEEN 2000001 AND 2999999), ADD CONSTRAINT uq_brokerage_partner_code UNIQUE ("PartnerCode");
        ALTER TABLE central_organization_directory ALTER COLUMN "PartnerCode" SET DEFAULT nextval('central_organization_partner_code_seq'), ALTER COLUMN "PartnerCode" SET NOT NULL,
            ADD CONSTRAINT ck_organization_partner_code CHECK ("PartnerCode" BETWEEN 3000001 AND 3999999), ADD CONSTRAINT uq_organization_partner_code UNIQUE ("PartnerCode");

        ALTER SEQUENCE central_bank_partner_code_seq OWNED BY central_bank_directory."PartnerCode";
        ALTER SEQUENCE central_brokerage_partner_code_seq OWNED BY brokerage_partners."PartnerCode";
        ALTER SEQUENCE central_organization_partner_code_seq OWNED BY central_organization_directory."PartnerCode";

        CREATE FUNCTION prevent_partner_code_change() RETURNS trigger LANGUAGE plpgsql AS $immutable$
        BEGIN
            IF NEW."PartnerCode" IS DISTINCT FROM OLD."PartnerCode" THEN
                RAISE EXCEPTION 'Partner code is immutable';
            END IF;
            RETURN NEW;
        END; $immutable$;
        CREATE TRIGGER bank_partner_code_immutable BEFORE UPDATE OF "PartnerCode" ON central_bank_directory FOR EACH ROW EXECUTE FUNCTION prevent_partner_code_change();
        CREATE TRIGGER brokerage_partner_code_immutable BEFORE UPDATE OF "PartnerCode" ON brokerage_partners FOR EACH ROW EXECUTE FUNCTION prevent_partner_code_change();
        CREATE TRIGGER organization_partner_code_immutable BEFORE UPDATE OF "PartnerCode" ON central_organization_directory FOR EACH ROW EXECUTE FUNCTION prevent_partner_code_change();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $guard$ BEGIN
            IF EXISTS (SELECT 1 FROM central_bank_directory) OR EXISTS (SELECT 1 FROM brokerage_partners) OR EXISTS (SELECT 1 FROM central_organization_directory)
                OR (SELECT is_called FROM central_bank_partner_code_seq)
                OR (SELECT is_called FROM central_brokerage_partner_code_seq)
                OR (SELECT is_called FROM central_organization_partner_code_seq) THEN
                RAISE EXCEPTION 'Cannot remove issued partner codes';
            END IF;
        END; $guard$;
        DROP TRIGGER bank_partner_code_immutable ON central_bank_directory;
        DROP TRIGGER brokerage_partner_code_immutable ON brokerage_partners;
        DROP TRIGGER organization_partner_code_immutable ON central_organization_directory;
        DROP FUNCTION prevent_partner_code_change();
        ALTER TABLE central_bank_directory DROP COLUMN "PartnerCode";
        ALTER TABLE brokerage_partners DROP COLUMN "PartnerCode";
        ALTER TABLE central_organization_directory DROP COLUMN "PartnerCode";
        """);
}
