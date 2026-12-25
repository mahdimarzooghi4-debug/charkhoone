using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261225190000_AddBrokerageAgreementReadGrants")]
public sealed class AddBrokerageAgreementReadGrants : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.brokerage_agreement_read_grants (
            "BrokerageId" uuid NOT NULL,
            "UserId" uuid NOT NULL,
            "Subject" varchar(256) NOT NULL CHECK (length("Subject")>0),
            "MembershipUpdatedAtUtc" timestamptz NOT NULL,
            "AuthorizedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RevokedAtUtc" timestamptz,
            PRIMARY KEY ("BrokerageId", "UserId"),
            FOREIGN KEY ("BrokerageId", "UserId") REFERENCES public.brokerage_staff("BrokerageId", "UserId") ON DELETE RESTRICT,
            CHECK (("RevokedBy" IS NULL AND "RevokedAtUtc" IS NULL) OR ("RevokedBy" IS NOT NULL AND "RevokedAtUtc" IS NOT NULL))
        );
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN IF EXISTS (SELECT 1 FROM public.brokerage_agreement_read_grants) THEN RAISE EXCEPTION 'Cannot remove brokerage grant history'; END IF; END $$;
        DROP TABLE public.brokerage_agreement_read_grants;
        """);
}
