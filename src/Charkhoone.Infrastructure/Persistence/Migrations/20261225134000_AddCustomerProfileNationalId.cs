using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261225134000_AddCustomerProfileNationalId")]
public sealed class AddCustomerProfileNationalId : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE public.customer_profile_national_id (
            user_id uuid PRIMARY KEY REFERENCES public.users("Id") ON DELETE RESTRICT,
            ciphertext bytea NOT NULL CHECK (octet_length(ciphertext)=39),
            updated_at timestamptz NOT NULL
        );
        -- The versioned AEAD ciphertext format contains no raw identifier.
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $guard$ BEGIN
            IF EXISTS (SELECT 1 FROM public.customer_profile_national_id) THEN
                RAISE EXCEPTION 'Review and securely export customer profile national IDs before rollback';
            END IF;
        END; $guard$;
        DROP TABLE public.customer_profile_national_id;
        """);
}
