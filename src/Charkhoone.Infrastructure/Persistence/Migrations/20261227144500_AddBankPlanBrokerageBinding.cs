using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227144500_AddBankPlanBrokerageBinding")]
public sealed class AddBankPlanBrokerageBinding : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE central_bank_brokerage_relationships (
          "Id" uuid PRIMARY KEY,
          "BankPartnerId" uuid NOT NULL REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
          "BrokerageId" uuid NOT NULL REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
          "AuthorizedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
          "AuthorizedAtUtc" timestamptz NOT NULL,
          "RevokedBy" uuid REFERENCES users("Id") ON DELETE RESTRICT,
          "RevokedAtUtc" timestamptz,
          CONSTRAINT ck_bank_brokerage_relationship_revocation CHECK (("RevokedBy" IS NULL)=("RevokedAtUtc" IS NULL) AND ("RevokedAtUtc" IS NULL OR "RevokedAtUtc">="AuthorizedAtUtc")),
          CONSTRAINT uq_bank_brokerage_relationship_identity UNIQUE ("Id","BankPartnerId","BrokerageId")
        );
        CREATE UNIQUE INDEX uq_bank_brokerage_relationship_active ON central_bank_brokerage_relationships ("BankPartnerId","BrokerageId") WHERE "RevokedAtUtc" IS NULL;
        ALTER TABLE central_bank_plan_drafts ADD COLUMN "BrokerageRelationshipId" uuid REFERENCES central_bank_brokerage_relationships("Id") ON DELETE RESTRICT;
        CREATE TABLE bank_loan_plan_brokerage_bindings (
          "PlanVersionId" uuid PRIMARY KEY REFERENCES bank_loan_plan_versions("Id") ON DELETE RESTRICT,
          "RelationshipId" uuid NOT NULL,
          "BankPartnerId" uuid NOT NULL,
          "BrokerageId" uuid NOT NULL,
          "BoundAtUtc" timestamptz NOT NULL,
          FOREIGN KEY ("RelationshipId","BankPartnerId","BrokerageId") REFERENCES central_bank_brokerage_relationships("Id","BankPartnerId","BrokerageId") ON DELETE RESTRICT,
          UNIQUE ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId")
        );
        CREATE TABLE credit_application_brokerage_bindings (
          "ApplicationId" uuid PRIMARY KEY REFERENCES credit_applications("Id") ON DELETE RESTRICT,
          "PlanVersionId" uuid NOT NULL,
          "RelationshipId" uuid NOT NULL,
          "BankPartnerId" uuid NOT NULL,
          "BrokerageId" uuid NOT NULL,
          "AcceptedAtUtc" timestamptz NOT NULL,
          FOREIGN KEY ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId") REFERENCES bank_loan_plan_brokerage_bindings("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId") ON DELETE RESTRICT
        );
        CREATE FUNCTION validate_bank_plan_brokerage_binding() RETURNS trigger LANGUAGE plpgsql
          AS $binding$ BEGIN
            IF NOT EXISTS(SELECT 1 FROM bank_loan_plan_versions v JOIN central_bank_directory d ON d."BankId"=v."BankId"
              JOIN central_bank_brokerage_relationships r ON r."BankPartnerId"=d."Id" AND r."Id"=NEW."RelationshipId"
              JOIN brokerage_partners p ON p."Id"=r."BrokerageId" AND p."IsActive"
              WHERE v."Id"=NEW."PlanVersionId" AND v."Status"='Published' AND d."Id"=NEW."BankPartnerId"
                AND r."BrokerageId"=NEW."BrokerageId" AND r."RevokedAtUtc" IS NULL)
            THEN RAISE EXCEPTION 'Invalid bank plan brokerage destination'; END IF;
            RETURN NEW;
          END; $binding$;
        CREATE TRIGGER bank_plan_brokerage_binding_exact BEFORE INSERT ON bank_loan_plan_brokerage_bindings
          FOR EACH ROW EXECUTE FUNCTION validate_bank_plan_brokerage_binding();
        CREATE FUNCTION validate_credit_application_brokerage_binding() RETURNS trigger LANGUAGE plpgsql
          AS $binding$ BEGIN
            IF NOT EXISTS(SELECT 1 FROM credit_applications a JOIN bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
              JOIN bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id"
              JOIN central_bank_brokerage_relationships r ON r."Id"=b."RelationshipId" AND r."RevokedAtUtc" IS NULL
              JOIN brokerage_partners p ON p."Id"=b."BrokerageId" AND p."IsActive"
              WHERE a."Id"=NEW."ApplicationId" AND a."Status"='PropertyContractPending' AND v."Status"='Published'
                AND b."PlanVersionId"=NEW."PlanVersionId" AND b."RelationshipId"=NEW."RelationshipId"
                AND b."BankPartnerId"=NEW."BankPartnerId" AND b."BrokerageId"=NEW."BrokerageId")
            THEN RAISE EXCEPTION 'Invalid accepted brokerage destination'; END IF;
            RETURN NEW;
          END; $binding$;
        CREATE TRIGGER credit_application_brokerage_binding_exact BEFORE INSERT ON credit_application_brokerage_bindings
          FOR EACH ROW EXECUTE FUNCTION validate_credit_application_brokerage_binding();
        CREATE FUNCTION reject_bank_plan_brokerage_binding_mutation() RETURNS trigger LANGUAGE plpgsql
          AS $$ BEGIN RAISE EXCEPTION 'Published and accepted brokerage destinations are immutable'; END $$;
        CREATE TRIGGER bank_plan_brokerage_binding_immutable BEFORE UPDATE OR DELETE ON bank_loan_plan_brokerage_bindings
          FOR EACH ROW EXECUTE FUNCTION reject_bank_plan_brokerage_binding_mutation();
        CREATE TRIGGER credit_application_brokerage_binding_immutable BEFORE UPDATE OR DELETE ON credit_application_brokerage_bindings
          FOR EACH ROW EXECUTE FUNCTION reject_bank_plan_brokerage_binding_mutation();
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM bank_loan_plan_brokerage_bindings) OR EXISTS(SELECT 1 FROM credit_application_brokerage_bindings)
          OR EXISTS(SELECT 1 FROM central_bank_brokerage_relationships)
          THEN RAISE EXCEPTION 'Cannot remove bank brokerage binding evidence'; END IF; END $$;
        DROP TABLE credit_application_brokerage_bindings;
        DROP TABLE bank_loan_plan_brokerage_bindings;
        ALTER TABLE central_bank_plan_drafts DROP COLUMN "BrokerageRelationshipId";
        DROP TABLE central_bank_brokerage_relationships;
        DROP FUNCTION reject_bank_plan_brokerage_binding_mutation();
        DROP FUNCTION validate_bank_plan_brokerage_binding();
        DROP FUNCTION validate_credit_application_brokerage_binding();
        """);
}
