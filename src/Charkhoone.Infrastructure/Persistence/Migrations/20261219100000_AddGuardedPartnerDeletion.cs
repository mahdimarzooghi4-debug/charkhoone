using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261219100000_AddGuardedPartnerDeletion")]
public sealed class AddGuardedPartnerDeletion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- The runtime receives EXECUTE only, not DELETE on partner or financial tables.
        CREATE FUNCTION public.charkhoone_delete_unused_partner(kind text, partner uuid, actor uuid) RETURNS text
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $guard$
        DECLARE
            partner_name text;
            partner_code integer;
            external_key text;
            enabled boolean;
            aggregate_type text;
        BEGIN
            IF partner IS NULL OR partner = '00000000-0000-0000-0000-000000000000'::uuid
                OR actor IS NULL OR NOT EXISTS (SELECT 1 FROM public.users WHERE "Id" = actor)
                OR kind IS NULL OR kind NOT IN ('banks','organizations','brokerages') THEN
                RETURN 'conflict';
            END IF;
            -- Same transaction lock as registration; a stale registration ID cannot recreate a deleted partner.
            PERFORM pg_advisory_xact_lock(hashtextextended('partner-directory:' || kind || ':' || partner::text,0));
            IF kind = 'banks' THEN
                aggregate_type := 'CentralBankDirectory';
                SELECT "Name","PartnerCode","BankId" INTO partner_name,partner_code,external_key
                    FROM public.central_bank_directory WHERE "Id" = partner FOR UPDATE;
                IF NOT FOUND THEN RETURN 'not_found'; END IF;
                -- External/provider keys may have dependencies outside this database; protect them.
                IF external_key IS DISTINCT FROM 'central-directory:' || partner::text THEN RETURN 'conflict'; END IF;
                LOCK TABLE public.bank_loan_plan_versions, public.frozen_principals, public.funding_allocations,
                    public.normal_settlements IN SHARE MODE;
                IF EXISTS (SELECT 1 FROM public.bank_loan_plan_versions WHERE "BankId" = external_key)
                    OR EXISTS (SELECT 1 FROM public.frozen_principals WHERE "BankId" = external_key)
                    OR EXISTS (SELECT 1 FROM public.funding_allocations WHERE "BankId" = external_key)
                    OR EXISTS (SELECT 1 FROM public.normal_settlements WHERE "BankId" = external_key) THEN RETURN 'conflict'; END IF;
                DELETE FROM public.central_bank_directory WHERE "Id" = partner;
            ELSIF kind = 'organizations' THEN
                aggregate_type := 'CentralOrganizationDirectory';
                SELECT "Name","PartnerCode" INTO partner_name,partner_code
                    FROM public.central_organization_directory WHERE "Id" = partner FOR UPDATE;
                IF NOT FOUND THEN RETURN 'not_found'; END IF;
                LOCK TABLE public.bank_loan_plan_organizations IN SHARE MODE;
                IF EXISTS (SELECT 1 FROM public.bank_loan_plan_organizations WHERE "OrganizationId" = partner) THEN RETURN 'conflict'; END IF;
                DELETE FROM public.central_organization_directory WHERE "Id" = partner;
            ELSE
                aggregate_type := 'BrokeragePartner';
                SELECT "Name","PartnerCode","IsActive" INTO partner_name,partner_code,enabled
                    FROM public.brokerage_partners WHERE "Id" = partner FOR UPDATE;
                IF NOT FOUND THEN RETURN 'not_found'; END IF;
                IF enabled THEN RETURN 'conflict'; END IF;
                DELETE FROM public.brokerage_partners WHERE "Id" = partner;
            END IF;
            -- Every directory relationship in the current schema is either addressed above or ON DELETE RESTRICT.
            INSERT INTO public.audit_events ("Id","AggregateType","AggregateId","ActorId","Action","Reason","OccurredAtUtc")
            VALUES (gen_random_uuid(),aggregate_type,partner,'user:' || actor::text,'partner_directory_deleted',
                json_build_object('name',partner_name,'partnerCode',partner_code)::text,clock_timestamp());
            RETURN 'deleted';
        EXCEPTION WHEN foreign_key_violation THEN
            -- All work in this block rolls back, including deletion and the audit event.
            RETURN 'conflict';
        END;
        $guard$;
        REVOKE ALL ON FUNCTION public.charkhoone_delete_unused_partner(text,uuid,uuid) FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION public.charkhoone_delete_unused_partner(text,uuid,uuid);
        """);
}
