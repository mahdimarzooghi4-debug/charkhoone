using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215190000_AddInternalStaffPermissionChanges")]
public sealed class AddInternalStaffPermissionChanges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE internal_staff_directory_permissions
            ADD COLUMN "Revision" bigint NOT NULL DEFAULT 1 CHECK ("Revision" >= 1);
        CREATE TABLE internal_staff_directory_permission_changes (
            "NominationId" uuid NOT NULL REFERENCES internal_staff_directory_permissions("NominationId") ON DELETE RESTRICT,
            "Revision" bigint NOT NULL CHECK ("Revision" >= 2),
            "OldCanReadBanks" boolean NOT NULL,
            "OldCanReadOrganizations" boolean NOT NULL,
            "OldCanReadBrokerages" boolean NOT NULL,
            "NewCanReadBanks" boolean NOT NULL,
            "NewCanReadOrganizations" boolean NOT NULL,
            "NewCanReadBrokerages" boolean NOT NULL,
            "ChangedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "ChangedAtUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("NominationId", "Revision"),
            CHECK ("OldCanReadBanks" OR "OldCanReadOrganizations" OR "OldCanReadBrokerages"),
            CHECK ("NewCanReadBanks" OR "NewCanReadOrganizations" OR "NewCanReadBrokerages"),
            CHECK ("OldCanReadBanks" <> "NewCanReadBanks" OR
                   "OldCanReadOrganizations" <> "NewCanReadOrganizations" OR
                   "OldCanReadBrokerages" <> "NewCanReadBrokerages")
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM internal_staff_directory_permission_changes) THEN
                RAISE EXCEPTION 'Cannot remove recorded staff permission history';
            END IF;
        END $$;
        DROP TABLE internal_staff_directory_permission_changes;
        ALTER TABLE internal_staff_directory_permissions DROP COLUMN "Revision";
        """);
}
