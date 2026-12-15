using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215200000_AddInternalStaffOperationRevisions")]
public sealed class AddInternalStaffOperationRevisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE internal_staff_operation_revisions (
            "NominationId" uuid NOT NULL REFERENCES internal_staff_nominations("Id") ON DELETE RESTRICT,
            "Capability" text NOT NULL CHECK ("Capability" IN ('cases.queue.read', 'payments.queue.read')),
            "Revision" bigint NOT NULL CHECK ("Revision" > 0),
            "Allowed" boolean NOT NULL,
            "ChangedBy" uuid NOT NULL REFERENCES users("Id") ON DELETE RESTRICT,
            "ChangedAtUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("NominationId", "Capability", "Revision")
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM internal_staff_operation_revisions) THEN
                RAISE EXCEPTION 'Cannot remove recorded staff operation permission history';
            END IF;
        END $$;
        DROP TABLE internal_staff_operation_revisions;
        """);
}
