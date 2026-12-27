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
        """);
}
