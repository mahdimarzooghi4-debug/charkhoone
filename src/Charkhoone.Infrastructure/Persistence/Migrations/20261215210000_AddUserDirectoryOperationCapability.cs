using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261215210000_AddUserDirectoryOperationCapability")]
public sealed class AddUserDirectoryOperationCapability : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE internal_staff_operation_revisions
            DROP CONSTRAINT "internal_staff_operation_revisions_Capability_check";
        ALTER TABLE internal_staff_operation_revisions
            ADD CONSTRAINT "CK_internal_staff_operation_capability"
            CHECK ("Capability" IN ('cases.queue.read', 'payments.queue.read', 'users.directory.read'));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM internal_staff_operation_revisions WHERE "Capability" = 'users.directory.read') THEN
                RAISE EXCEPTION 'Cannot remove recorded user directory permission history';
            END IF;
        END $$;
        ALTER TABLE internal_staff_operation_revisions DROP CONSTRAINT "CK_internal_staff_operation_capability";
        ALTER TABLE internal_staff_operation_revisions
            ADD CONSTRAINT "internal_staff_operation_revisions_Capability_check"
            CHECK ("Capability" IN ('cases.queue.read', 'payments.queue.read'));
        """);
}
