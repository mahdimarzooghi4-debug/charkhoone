using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261224190000_AddCustomerStatusSms")]
public sealed class AddCustomerStatusSms : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.customer_status_sms (
            id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            source_kind text NOT NULL CHECK (source_kind IN ('Contract','Payment')),
            source_id uuid NOT NULL,
            contract_id uuid NOT NULL,
            recipient_user_id uuid NOT NULL,
            subject text NOT NULL,
            recipient_role text NOT NULL CHECK (recipient_role IN ('Owner','Tenant')),
            target_status text NOT NULL,
            occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            state text NOT NULL DEFAULT 'Pending' CHECK (state IN ('Pending','Attempted','Accepted','Unconfirmed','Skipped')),
            processed_at timestamptz,
            provider_message_id bigint
        );
        CREATE INDEX ix_customer_status_sms_pending ON public.customer_status_sms (occurred_at,id) WHERE state='Pending';
        CREATE INDEX ix_customer_status_sms_source_recipient ON public.customer_status_sms (source_kind,source_id,recipient_user_id,occurred_at);
        CREATE FUNCTION public.charkhoone_capture_customer_status_sms() RETURNS trigger
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $capture$
        BEGIN
            IF NEW."Status" IS NOT DISTINCT FROM OLD."Status" THEN RETURN NEW; END IF;
            IF TG_TABLE_NAME = 'lease_contracts' THEN
                INSERT INTO public.customer_status_sms(source_kind,source_id,contract_id,recipient_user_id,subject,recipient_role,target_status)
                SELECT 'Contract',NEW."Id",NEW."Id",u."Id",u."OidcSubject",party.role,NEW."Status"
                FROM (VALUES (NEW."OwnerUserId",'Owner'),(NEW."TenantUserId",'Tenant')) AS party(user_id,role)
                JOIN public.users u ON u."Id"=party.user_id
                WHERE u."OidcSubject" <> '' AND party.user_id <> '00000000-0000-0000-0000-000000000000'::uuid
                  AND (party.role='Owner' OR NEW."OwnerUserId" IS DISTINCT FROM NEW."TenantUserId");
            ELSIF TG_TABLE_NAME = 'payment_instructions' THEN
                INSERT INTO public.customer_status_sms(source_kind,source_id,contract_id,recipient_user_id,subject,recipient_role,target_status)
                SELECT 'Payment',NEW."Id",c."Id",u."Id",u."OidcSubject",CASE m."Kind" WHEN 'OwnerPayment' THEN 'Owner' ELSE 'Tenant' END,NEW."Status"
                FROM public.monthly_obligation_components m
                JOIN public.monthly_obligations o ON o."Id"=m."MonthlyObligationId" AND o."Id"=NEW."ObligationId"
                JOIN public.lease_contracts c ON c."Id"=o."ContractId"
                JOIN public.users u ON u."Id"=CASE m."Kind" WHEN 'OwnerPayment' THEN c."OwnerUserId" WHEN 'BankInterest' THEN c."TenantUserId" END
                WHERE m."PaymentInstructionId"=NEW."Id" AND m."Kind" IN ('OwnerPayment','BankInterest') AND u."OidcSubject" <> '';
            END IF;
            RETURN NEW;
        END;
        $capture$;
        REVOKE ALL ON FUNCTION public.charkhoone_capture_customer_status_sms() FROM PUBLIC;
        CREATE TRIGGER customer_contract_status_sms AFTER UPDATE OF "Status" ON public.lease_contracts
        FOR EACH ROW EXECUTE FUNCTION public.charkhoone_capture_customer_status_sms();
        CREATE TRIGGER customer_payment_status_sms AFTER UPDATE OF "Status" ON public.payment_instructions
        FOR EACH ROW EXECUTE FUNCTION public.charkhoone_capture_customer_status_sms();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $guard$ BEGIN
            IF EXISTS (SELECT 1 FROM public.customer_status_sms) THEN
                RAISE EXCEPTION 'Export and review customer SMS delivery audit before rollback';
            END IF;
        END; $guard$;
        DROP TRIGGER customer_contract_status_sms ON public.lease_contracts;
        DROP TRIGGER customer_payment_status_sms ON public.payment_instructions;
        DROP FUNCTION public.charkhoone_capture_customer_status_sms();
        DROP TABLE public.customer_status_sms;
        """);
}
