using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227176000_AddStructuredMonthlyPayoutRequests")]
public sealed class AddStructuredMonthlyPayoutRequests:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        -- Payouts use the trusted contract's owner and bank schedule, not its
        -- payer shares. A request reserves no cash and approves no execution.
        CREATE FUNCTION public.structured_monthly_payout_request_id(c uuid,n integer,p text) RETURNS uuid
          LANGUAGE sql IMMUTABLE STRICT SET search_path=pg_catalog,public AS $id$
            SELECT substr(encode(sha256(convert_to('ck-structured-monthly-payout-v1:'||c::text||':'||n::text||':'||p,'UTF8')),'hex'),1,32)::uuid
          $id$;
        CREATE TABLE public.structured_monthly_payout_requests(
          "Id" uuid PRIMARY KEY,
          "ContractId" uuid NOT NULL,
          "ContractMonthNumber" integer NOT NULL CHECK("ContractMonthNumber" BETWEEN 1 AND 12),
          "Purpose" text NOT NULL CHECK("Purpose"=ANY(ARRAY['OwnerPayout'::text,'BankRemittance'::text])),
          "PayeePartyId" uuid NOT NULL CHECK("PayeePartyId"<>'00000000-0000-0000-0000-000000000000'),
          "AmountRial" numeric NOT NULL CHECK("AmountRial">0 AND "AmountRial"=trunc("AmountRial") AND "AmountRial"::text NOT IN ('NaN','Infinity','-Infinity')),
          "RequestedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
          "RequestedAtUtc" timestamptz NOT NULL,
          UNIQUE("ContractId","ContractMonthNumber","Purpose"),
          FOREIGN KEY("ContractId","ContractMonthNumber") REFERENCES public.structured_contract_payer_months("ContractId","ContractMonthNumber") ON DELETE RESTRICT,
          CHECK("Id"=public.structured_monthly_payout_request_id("ContractId","ContractMonthNumber","Purpose"))
        );
        -- Freeze the trusted payee and base schedule for structured contracts.
        -- Lifecycle changes remain possible; financial terms do not.
        CREATE FUNCTION public.guard_structured_payout_base_terms() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $base$
        DECLARE cid uuid;
        BEGIN
          IF TG_TABLE_NAME='lease_contracts' THEN cid:=OLD."Id"; ELSE cid:=OLD."ContractId"; END IF;
          IF TG_TABLE_NAME<>'lease_contracts' THEN
            PERFORM 1 FROM public.lease_contracts WHERE "Id"=cid FOR UPDATE;
          END IF;
          IF EXISTS(SELECT 1 FROM public.structured_contract_payer_terms WHERE "ContractId"=cid) THEN
            IF TG_TABLE_NAME='lease_contracts' AND TG_OP='UPDATE' THEN
              IF NEW."OwnerUserId" IS DISTINCT FROM OLD."OwnerUserId" OR NEW."TenantUserId" IS DISTINCT FROM OLD."TenantUserId"
                OR NEW."CreditApplicationId" IS DISTINCT FROM OLD."CreditApplicationId" OR NEW."BankLoanPlanId" IS DISTINCT FROM OLD."BankLoanPlanId"
                OR NEW."BankLoanPlanVersion" IS DISTINCT FROM OLD."BankLoanPlanVersion" THEN
                RAISE EXCEPTION 'Structured payout parties are immutable' USING ERRCODE='23514';
              END IF;
            ELSE
              RAISE EXCEPTION 'Structured payout base schedule/terms are immutable' USING ERRCODE='23514';
            END IF;
          END IF;
          IF TG_OP='DELETE' THEN RETURN OLD; END IF;
          RETURN NEW;
        END; $base$;
        CREATE TRIGGER structured_payout_contract_parties_guard BEFORE UPDATE ON public.lease_contracts
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_payout_base_terms();
        CREATE TRIGGER structured_payout_base_terms_guard BEFORE UPDATE OR DELETE ON public.lease_contract_terms
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_payout_base_terms();
        CREATE TRIGGER structured_payout_base_schedule_guard BEFORE UPDATE OR DELETE ON public.lease_contract_schedule_months
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_payout_base_terms();
        REVOKE ALL ON FUNCTION public.guard_structured_payout_base_terms() FROM PUBLIC;

        -- The original collection fence already prohibits legacy obligations.
        -- Also prohibit a pre-existing, independent legacy approved payout claim.
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.structured_contract_payer_terms h
          JOIN public.approved_payment_execution_claims c ON c."ContractId"=h."ContractId"
          WHERE c."Purpose"::text=ANY(ARRAY['OwnerPayout'::text,'BankRemittance'::text]))
          THEN RAISE EXCEPTION 'Cannot reinterpret existing structured payout claims'; END IF; END $$;
        INSERT INTO public.monthly_contract_route_guards("ContractId","Route")
          SELECT DISTINCT c."ContractId",'legacy' FROM public.approved_payment_execution_claims c
          WHERE c."ContractId" IS NOT NULL AND c."Purpose"::text=ANY(ARRAY['OwnerPayout'::text,'BankRemittance'::text])
          ON CONFLICT DO NOTHING;
        CREATE FUNCTION public.guard_structured_payout_header() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $header$
        BEGIN
          PERFORM 1 FROM public.lease_contracts WHERE "Id"=NEW."ContractId" FOR UPDATE;
          IF EXISTS(SELECT 1 FROM public.approved_payment_execution_claims c WHERE c."ContractId"=NEW."ContractId"
            AND c."Purpose"::text=ANY(ARRAY['OwnerPayout'::text,'BankRemittance'::text])) THEN
            RAISE EXCEPTION 'Cannot reinterpret legacy approved payout claims' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END; $header$;
        CREATE TRIGGER structured_payout_header_guard BEFORE INSERT ON public.structured_contract_payer_terms
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_payout_header();
        REVOKE ALL ON FUNCTION public.guard_structured_payout_header() FROM PUBLIC;

        CREATE VIEW public.structured_monthly_payout_read WITH (security_barrier=true) AS
          SELECT h."ContractId",l."Status" AS "ContractStatus",m."ContractMonthNumber",m."DueAtUtc",
            p.purpose AS "Purpose",p.party AS "PayeePartyId",p.amount AS "AmountRial",
            q."Id" AS "RequestId",q."RequestedAtUtc",e."AmountRial" AS "PaidRial",e."ConfirmedAtUtc"
          FROM public.structured_contract_payer_terms h
          JOIN public.structured_collection_fenced_contracts f ON f."ContractId"=h."ContractId"
          JOIN public.lease_contracts l ON l."Id"=h."ContractId" AND l."TenantUserId"=h."ApplicantUserId"
              AND l."CreditApplicationId"=h."ApplicationId" AND l."BankLoanPlanId"=h."PlanId" AND l."BankLoanPlanVersion"=h."PlanVersion"
          JOIN public.lease_contract_terms t ON t."ContractId"=h."ContractId" AND t."SourceReference"=h."SourceReference" AND t."CapturedAtUtc"=h."CapturedAtUtc"
          JOIN public.structured_contract_payer_months m ON m."ContractId"=h."ContractId"
          JOIN public.lease_contract_schedule_months s ON s."ContractId"=m."ContractId" AND s."ContractMonthNumber"=m."ContractMonthNumber" AND s."DueAtUtc"=m."DueAtUtc"
          CROSS JOIN LATERAL (VALUES ('OwnerPayout'::text,l."OwnerUserId",s."OwnerPaymentRial"),
              ('BankRemittance'::text,h."BankPartnerId",s."BankInterestRial")) p(purpose,party,amount)
          LEFT JOIN public.structured_monthly_payout_requests q ON q."ContractId"=h."ContractId" AND q."ContractMonthNumber"=m."ContractMonthNumber"
              AND q."Purpose"=p.purpose AND q."PayeePartyId"=p.party AND q."AmountRial"=p.amount
          LEFT JOIN public.brokerage_confirmed_approved_payment_evidence e ON e."InstructionId"=q."Id" AND e."ContractId"=h."ContractId"
              AND e."Purpose"=p.purpose AND e."DestinationPartyId"=p.party AND e."AmountRial"=p.amount
              AND e."SourceKind"='CharKhooneSettlement' AND e."DestinationKind"=CASE WHEN p.purpose='OwnerPayout' THEN 'Owner' ELSE 'Bank' END
              AND e."ConfirmedAtUtc">=q."RequestedAtUtc";

        CREATE FUNCTION public.guard_structured_monthly_payout_request() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $request$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable monthly payout request' USING ERRCODE='23514'; END IF;
          PERFORM 1 FROM public.lease_contracts WHERE "Id"=NEW."ContractId" FOR UPDATE;
          IF NOT EXISTS(SELECT 1 FROM public.structured_monthly_payout_read r WHERE r."ContractId"=NEW."ContractId"
            AND r."ContractMonthNumber"=NEW."ContractMonthNumber" AND r."Purpose"=NEW."Purpose" AND r."ContractStatus"='Active'
            AND r."PayeePartyId"=NEW."PayeePartyId" AND r."AmountRial"=NEW."AmountRial"
            AND r."DueAtUtc"<=NEW."RequestedAtUtc" AND r."DueAtUtc"<=clock_timestamp())
          THEN RAISE EXCEPTION 'Payout request must match exact active due schedule' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END; $request$;
        CREATE TRIGGER structured_monthly_payout_request_guard BEFORE INSERT OR UPDATE OR DELETE ON public.structured_monthly_payout_requests
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_monthly_payout_request();
        REVOKE ALL ON FUNCTION public.guard_structured_monthly_payout_request() FROM PUBLIC;

        CREATE FUNCTION public.guard_structured_monthly_payout_claim() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $claim$
        BEGIN
          IF NEW."Purpose"::text=ANY(ARRAY['OwnerPayout'::text,'BankRemittance'::text]) AND NEW."ContractId" IS NOT NULL THEN
            PERFORM 1 FROM public.lease_contracts WHERE "Id"=NEW."ContractId" FOR UPDATE;
            -- Same unique route reservation as the structured header. In a
            -- stale snapshot a conflicting concurrent insert fails closed.
            IF NOT EXISTS(SELECT 1 FROM public.structured_collection_fenced_contracts f WHERE f."ContractId"=NEW."ContractId") THEN
              INSERT INTO public.monthly_contract_route_guards("ContractId","Route") VALUES(NEW."ContractId",'legacy') ON CONFLICT DO NOTHING;
              IF NOT EXISTS(SELECT 1 FROM public.monthly_contract_route_guards f WHERE f."ContractId"=NEW."ContractId" AND f."Route"='legacy') THEN
                RAISE EXCEPTION 'Conflicting monthly payout route' USING ERRCODE='23514';
              END IF;
            END IF;
          END IF;
          IF NEW."Purpose"::text=ANY(ARRAY['OwnerPayout'::text,'BankRemittance'::text]) AND
             EXISTS(SELECT 1 FROM public.structured_collection_fenced_contracts f WHERE f."ContractId"=NEW."ContractId") THEN
            IF NOT EXISTS(SELECT 1 FROM public.structured_monthly_payout_read r WHERE r."RequestId"=NEW."InstructionId"
              AND r."ContractId"=NEW."ContractId" AND r."Purpose"=NEW."Purpose" AND r."ContractStatus"='Active'
              AND r."PayeePartyId"=NEW."DestinationPartyId" AND r."AmountRial"=NEW."AmountRial" AND NEW."ApprovalId"<>r."RequestId"
              AND NEW."CreatedAtUtc">=r."RequestedAtUtc" AND NEW."CreatedAtUtc">=r."DueAtUtc"
              AND NEW."SourceKind"='CharKhooneSettlement' AND NEW."Mode"='AuthorizedTransfer'
              AND NEW."DestinationKind"=CASE WHEN r."Purpose"='OwnerPayout' THEN 'Owner' ELSE 'Bank' END)
            THEN RAISE EXCEPTION 'Wrong exact structured monthly payout request' USING ERRCODE='23514'; END IF;
          ELSIF EXISTS(SELECT 1 FROM public.structured_monthly_payout_requests q WHERE q."Id"=NEW."InstructionId") THEN
            RAISE EXCEPTION 'Structured payout instruction cannot execute as another route' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $claim$;
        CREATE TRIGGER structured_monthly_payout_claim_guard BEFORE INSERT ON public.approved_payment_execution_claims
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_monthly_payout_claim();
        REVOKE ALL ON FUNCTION public.guard_structured_monthly_payout_claim() FROM PUBLIC;
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.structured_monthly_payout_requests) THEN
          RAISE EXCEPTION 'Cannot remove structured payout history'; END IF; END $$;
        DROP TRIGGER structured_monthly_payout_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_structured_monthly_payout_claim();
        DROP TRIGGER structured_monthly_payout_request_guard ON public.structured_monthly_payout_requests;
        DROP FUNCTION public.guard_structured_monthly_payout_request();
        DROP VIEW public.structured_monthly_payout_read;
        DROP TABLE public.structured_monthly_payout_requests;
        DROP FUNCTION public.structured_monthly_payout_request_id(uuid,integer,text);
        DROP TRIGGER structured_payout_header_guard ON public.structured_contract_payer_terms;
        DROP FUNCTION public.guard_structured_payout_header();
        DROP TRIGGER structured_payout_base_schedule_guard ON public.lease_contract_schedule_months;
        DROP TRIGGER structured_payout_base_terms_guard ON public.lease_contract_terms;
        DROP TRIGGER structured_payout_contract_parties_guard ON public.lease_contracts;
        DROP FUNCTION public.guard_structured_payout_base_terms();
        """);
}
