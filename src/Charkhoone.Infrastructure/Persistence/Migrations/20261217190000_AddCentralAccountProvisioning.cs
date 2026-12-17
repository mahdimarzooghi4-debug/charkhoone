using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261217190000_AddCentralAccountProvisioning")]
public sealed class AddCentralAccountProvisioning : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE central_account_provisioning (
            "Id" uuid PRIMARY KEY,
            "Category" text NOT NULL,
            "BankId" uuid REFERENCES central_bank_directory("Id") ON DELETE RESTRICT,
            "OrganizationId" uuid REFERENCES central_organization_directory("Id") ON DELETE RESTRICT,
            "BrokerageId" uuid REFERENCES brokerage_partners("Id") ON DELETE RESTRICT,
            "ActorId" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "PayloadHash" text NOT NULL CHECK (length("PayloadHash") = 64),
            "UsernameHash" text NOT NULL CHECK (length("UsernameHash") = 64),
            "ExpectedMobile" text NOT NULL CHECK ("ExpectedMobile" ~ '^09[0-9]{9}
            "State" text NOT NULL CHECK ("State" IN ('pending','created','conflict','unknown')),
            "Subject" uuid,
            "RequestedAtUtc" timestamp with time zone NOT NULL,
            "CompletedAtUtc" timestamp with time zone,
            CHECK (
                ("Category" = 'internal-staff' AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 0)
                OR ("Category" = 'bank-manager' AND "BankId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 1)
                OR ("Category" = 'organization-manager' AND "OrganizationId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 1)
                OR ("Category" = 'brokerage-manager' AND "BrokerageId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 1)
            ),
            CHECK ("State" <> 'created' OR "Subject" IS NOT NULL),
            CHECK ("State" NOT IN ('pending','conflict') OR "Subject" IS NULL),
            CHECK (("State" = 'pending') = ("CompletedAtUtc" IS NULL))
        );
        CREATE UNIQUE INDEX ux_central_account_provisioning_username
            ON central_account_provisioning ("UsernameHash") WHERE "State" IN ('pending','created','unknown');
        CREATE UNIQUE INDEX ux_central_account_provisioning_mobile
            ON central_account_provisioning ("ExpectedMobile") WHERE "State" IN ('pending','created','unknown');
        CREATE UNIQUE INDEX ux_central_account_provisioning_created_subject
            ON central_account_provisioning ("Subject") WHERE "State" = 'created';
        CREATE INDEX ix_central_account_provisioning_subject ON central_account_provisioning ("Subject");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM central_account_provisioning) THEN
                RAISE EXCEPTION 'Cannot remove account provisioning evidence';
            END IF;
        END $$;
        DROP TABLE central_account_provisioning;
        """);
}
),
            "State" text NOT NULL CHECK ("State" IN ('pending','created','conflict','unknown')),
            "Subject" uuid,
            "RequestedAtUtc" timestamp with time zone NOT NULL,
            "CompletedAtUtc" timestamp with time zone,
            CHECK (
                ("Category" = 'internal-staff' AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 0)
                OR ("Category" = 'bank-manager' AND "BankId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 1)
                OR ("Category" = 'organization-manager' AND "OrganizationId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 1)
                OR ("Category" = 'brokerage-manager' AND "BrokerageId" IS NOT NULL AND num_nonnulls("BankId","OrganizationId","BrokerageId") = 1)
            ),
            CHECK ("State" <> 'created' OR "Subject" IS NOT NULL),
            CHECK ("State" NOT IN ('pending','conflict') OR "Subject" IS NULL),
            CHECK (("State" = 'pending') = ("CompletedAtUtc" IS NULL))
        );
        CREATE UNIQUE INDEX ux_central_account_provisioning_username
            ON central_account_provisioning ("UsernameHash") WHERE "State" IN ('pending','created','unknown');
        CREATE UNIQUE INDEX ux_central_account_provisioning_created_subject
            ON central_account_provisioning ("Subject") WHERE "State" = 'created';
        CREATE INDEX ix_central_account_provisioning_subject ON central_account_provisioning ("Subject");
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM central_account_provisioning) THEN
                RAISE EXCEPTION 'Cannot remove account provisioning evidence';
            END IF;
        END $$;
        DROP TABLE central_account_provisioning;
        """);
}
