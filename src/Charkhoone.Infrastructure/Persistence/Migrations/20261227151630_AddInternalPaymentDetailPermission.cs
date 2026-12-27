using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227151630_AddInternalPaymentDetailPermission")]
public sealed class AddInternalPaymentDetailPermission : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE internal_staff_operation_revisions DROP CONSTRAINT "CK_internal_staff_operation_capability";
        ALTER TABLE internal_staff_operation_revisions ADD CONSTRAINT "CK_internal_staff_operation_capability"
          CHECK ("Capability" IN ('cases.queue.read','payments.queue.read','users.directory.read','users.account.create','cases.detail.read','payments.detail.read'));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $payment_detail$ BEGIN
          IF EXISTS (SELECT 1 FROM internal_staff_operation_revisions WHERE "Capability"='payments.detail.read') THEN
            RAISE EXCEPTION 'Cannot remove recorded payment detail permission history';
          END IF;
        END; $payment_detail$;
        ALTER TABLE internal_staff_operation_revisions DROP CONSTRAINT "CK_internal_staff_operation_capability";
        ALTER TABLE internal_staff_operation_revisions ADD CONSTRAINT "CK_internal_staff_operation_capability"
          CHECK ("Capability" IN ('cases.queue.read','payments.queue.read','users.directory.read','users.account.create','cases.detail.read'));
        """);
}
