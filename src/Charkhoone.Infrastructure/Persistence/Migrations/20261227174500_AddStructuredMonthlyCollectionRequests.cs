using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227174500_AddStructuredMonthlyCollectionRequests")]
public sealed class AddStructuredMonthlyCollectionRequests : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        -- No legacy cutover: a contract irrevocably selects one monthly route.
        -- The unique key excludes concurrent transactions with older snapshots.
        CREATE TABLE public.monthly_contract_route_guards (
            "ContractId" uuid PRIMARY KEY REFERENCES public.lease_contracts("Id") ON DELETE RESTRICT,
            "Route" text NOT NULL CHECK ("Route" = ANY(ARRAY['legacy'::text,'structured'::text]))
        );
        INSERT INTO public.monthly_contract_route_guards("ContractId","Route")
          SELECT DISTINCT "ContractId",'legacy' FROM public.monthly_obligations;
        INSERT INTO public.monthly_contract_route_guards("ContractId","Route")
          SELECT "ContractId",'structured' FROM public.structured_contract_payer_terms;
        CREATE VIEW public.structured_collection_fenced_contracts WITH (security_barrier=true) AS
          SELECT "ContractId" FROM public.monthly_contract_route_guards WHERE "Route"='structured';
        CREATE FUNCTION public.reject_monthly_contract_route_mutation() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $immutable$
        BEGIN RAISE EXCEPTION 'Immutable monthly contract route' USING ERRCODE='23514'; END; $immutable$;
        CREATE TRIGGER monthly_contract_route_immutable BEFORE UPDATE OR DELETE ON public.monthly_contract_route_guards
          FOR EACH ROW EXECUTE FUNCTION public.reject_monthly_contract_route_mutation();
        CREATE FUNCTION public.reserve_monthly_contract_route() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $fence$
        DECLARE wanted text; existing text;
        BEGIN
          IF TG_OP='UPDATE' AND NEW."ContractId" IS DISTINCT FROM OLD."ContractId" THEN
            RAISE EXCEPTION 'Legacy obligation contract cannot be changed' USING ERRCODE='23514'; END IF;
          PERFORM 1 FROM public.lease_contracts WHERE "Id"=NEW."ContractId" FOR UPDATE;
          IF NOT FOUND THEN RAISE EXCEPTION 'Missing monthly contract' USING ERRCODE='23514'; END IF;
          wanted:=CASE WHEN TG_TABLE_NAME='structured_contract_payer_terms' THEN 'structured' ELSE 'legacy' END;
          IF wanted='structured' AND (EXISTS(SELECT 1 FROM public.monthly_obligations o WHERE o."ContractId"=NEW."ContractId") OR
            EXISTS(SELECT 1 FROM public.approved_payment_execution_claims c WHERE c."ContractId"=NEW."ContractId"
              AND c."Purpose"::text = ANY(ARRAY['TenantMonthly'::text,'OrganizationShare'::text]))) THEN
            RAISE EXCEPTION 'Existing legacy monthly route cannot be reinterpreted' USING ERRCODE='23514'; END IF;
          IF wanted='legacy' AND EXISTS(SELECT 1 FROM public.structured_contract_payer_terms p WHERE p."ContractId"=NEW."ContractId") THEN
            RAISE EXCEPTION 'Structured collection contract cannot create legacy monthly obligations' USING ERRCODE='23514'; END IF;
          INSERT INTO public.monthly_contract_route_guards("ContractId","Route") VALUES(NEW."ContractId",wanted) ON CONFLICT DO NOTHING;
          SELECT "Route" INTO existing FROM public.monthly_contract_route_guards WHERE "ContractId"=NEW."ContractId";
          IF existing IS DISTINCT FROM wanted THEN RAISE EXCEPTION 'Conflicting monthly contract route' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END; $fence$;
        CREATE TRIGGER reserve_structured_monthly_contract_route BEFORE INSERT ON public.structured_contract_payer_terms
          FOR EACH ROW EXECUTE FUNCTION public.reserve_monthly_contract_route();
        CREATE TRIGGER reserve_legacy_monthly_contract_route BEFORE INSERT OR UPDATE OF "ContractId" ON public.monthly_obligations
          FOR EACH ROW EXECUTE FUNCTION public.reserve_monthly_contract_route();
        REVOKE ALL ON FUNCTION public.reserve_monthly_contract_route() FROM PUBLIC;

        -- Stable own payer semantic request, not execution authorization.
        CREATE FUNCTION public.structured_monthly_collection_request_id(c uuid,n integer,p text) RETURNS uuid
          LANGUAGE sql IMMUTABLE STRICT SET search_path=pg_catalog,public AS $id$
            SELECT substr(encode(sha256(convert_to('ck-structured-monthly-collection-v1:'||c::text||':'||n::text||':'||p,'UTF8')),'hex'),1,32)::uuid
          $id$;
        CREATE TABLE public.structured_monthly_collection_requests (
            "Id" uuid PRIMARY KEY,
            "ContractId" uuid NOT NULL,
            "ContractMonthNumber" integer NOT NULL CHECK("ContractMonthNumber" BETWEEN 1 AND 12),
            "Purpose" text NOT NULL CHECK("Purpose" = ANY(ARRAY['TenantMonthly'::text,'OrganizationShare'::text])),
            "PayerPartyId" uuid NOT NULL CHECK("PayerPartyId"<>'00000000-0000-0000-0000-000000000000'),
            "AmountRial" numeric NOT NULL CHECK("AmountRial">0 AND "AmountRial"::text NOT IN ('NaN','Infinity','-Infinity') AND "AmountRial"=trunc("AmountRial")),
            "RequestedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "RequestedAtUtc" timestamptz NOT NULL,
            UNIQUE("ContractId","ContractMonthNumber","Purpose"),
            FOREIGN KEY("ContractId","ContractMonthNumber") REFERENCES public.structured_contract_payer_months("ContractId","ContractMonthNumber") ON DELETE RESTRICT,
            CHECK("Id"=public.structured_monthly_collection_request_id("ContractId","ContractMonthNumber","Purpose"))
        );
        CREATE VIEW public.structured_monthly_collection_read WITH (security_barrier=true) AS
        SELECT h."ContractId",h."ApplicantUserId",h."OrganizationId",h."ConsentId",l."Status" AS "ContractStatus",
          m."ContractMonthNumber",m."DueAtUtc",p.purpose AS "Purpose",p.party AS "PayerPartyId",p.amount AS "AmountRial",
          q."Id" AS "RequestId",q."RequestedAtUtc",e."AmountRial" AS "PaidRial",e."ConfirmedAtUtc"
        FROM public.structured_contract_payer_terms h
        JOIN public.structured_contract_payer_months m ON m."ContractId"=h."ContractId"
        JOIN public.lease_contracts l ON l."Id"=h."ContractId"
        JOIN public.structured_collection_fenced_contracts f ON f."ContractId"=h."ContractId"
        CROSS JOIN LATERAL (VALUES ('TenantMonthly'::text,h."ApplicantUserId",m."TenantPaymentRial"),
          ('OrganizationShare'::text,h."OrganizationId",m."OrganizationPaymentRial")) p(purpose,party,amount)
        LEFT JOIN public.structured_monthly_collection_requests q ON q."ContractId"=h."ContractId" AND q."ContractMonthNumber"=m."ContractMonthNumber"
          AND q."Purpose"=p.purpose AND q."PayerPartyId"=p.party AND q."AmountRial"=p.amount
        LEFT JOIN public.brokerage_confirmed_approved_payment_evidence e ON e."InstructionId"=q."Id" AND e."ContractId"=h."ContractId"
          AND e."Purpose"=p.purpose AND e."SourcePartyId"=p.party AND e."AmountRial"=p.amount
          AND e."SourceKind"=CASE WHEN p.purpose='TenantMonthly' THEN 'Tenant' ELSE 'Organization' END
          AND e."DestinationKind"='CharKhooneSettlement' AND e."ConfirmedAtUtc">=q."RequestedAtUtc"
        WHERE p.party IS NOT NULL;

        CREATE FUNCTION public.guard_structured_monthly_collection_request() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $request_guard$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable monthly collection request' USING ERRCODE='23514'; END IF;
          PERFORM 1 FROM public.lease_contracts WHERE "Id"=NEW."ContractId" FOR UPDATE;
          IF NOT EXISTS(SELECT 1 FROM public.structured_monthly_collection_read r
            WHERE r."ContractId"=NEW."ContractId" AND r."ContractMonthNumber"=NEW."ContractMonthNumber" AND r."Purpose"=NEW."Purpose"
              AND r."ContractStatus"='Active' AND r."PayerPartyId"=NEW."PayerPartyId" AND r."AmountRial"=NEW."AmountRial"
              AND r."DueAtUtc"<=NEW."RequestedAtUtc" AND r."DueAtUtc"<=clock_timestamp()
              AND (NEW."Purpose"='TenantMonthly' AND NEW."RequestedBy"=r."ApplicantUserId" OR
                   NEW."Purpose"='OrganizationShare' AND EXISTS(SELECT 1 FROM public.central_organization_manager_nominations n
                     JOIN public.users u ON u."Id"=n."UserId"
                     JOIN public.central_organization_read_grants g ON g."NominationId"=n."Id" AND g."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL
                     JOIN public.organization_plan_acceptance_grants a ON a."NominationId"=n."Id" AND a."Subject"=u."OidcSubject" AND a."RevokedAtUtc" IS NULL
                     JOIN public.central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
                     WHERE n."PartnerId"=r."OrganizationId" AND n."UserId"=NEW."RequestedBy" AND n."CancelledAtUtc" IS NULL
                       AND p."Category"='organization-manager' AND p."OrganizationId"=r."OrganizationId" AND p."State"='created' AND p."ActivationState"='activated'
                       AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=p."Subject" AND
                         (x."Category"<>'organization-manager' OR x."OrganizationId" IS DISTINCT FROM r."OrganizationId" OR x."State"<>'created' OR x."ActivationState"<>'activated'))))
              AND NOT EXISTS(SELECT 1 FROM public.structured_monthly_collection_read older WHERE older."ContractId"=r."ContractId"
                AND older."Purpose"=r."Purpose" AND older."ContractMonthNumber"<r."ContractMonthNumber" AND older."AmountRial">0 AND older."PaidRial" IS NULL))
          THEN RAISE EXCEPTION 'Request does not match exact due payer share/current scope' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END; $request_guard$;
        CREATE TRIGGER structured_monthly_collection_request_guard BEFORE INSERT OR UPDATE OR DELETE ON public.structured_monthly_collection_requests
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_monthly_collection_request();
        REVOKE ALL ON FUNCTION public.guard_structured_monthly_collection_request() FROM PUBLIC;

        CREATE FUNCTION public.guard_structured_monthly_collection_claim() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $claim_guard$
        DECLARE structured boolean;
        BEGIN
          IF NEW."Purpose"::text = ANY(ARRAY['TenantMonthly'::text,'OrganizationShare'::text]) AND NEW."ContractId" IS NOT NULL THEN
            PERFORM 1 FROM public.lease_contracts WHERE "Id"=NEW."ContractId" FOR UPDATE;
          END IF;
          SELECT EXISTS(SELECT 1 FROM public.structured_collection_fenced_contracts f WHERE f."ContractId"=NEW."ContractId") INTO structured;
          IF structured AND NEW."Purpose"::text = ANY(ARRAY['TenantMonthly'::text,'OrganizationShare'::text]) THEN
            IF NOT EXISTS(SELECT 1 FROM public.structured_monthly_collection_read r WHERE r."RequestId"=NEW."InstructionId"
              AND r."ContractId"=NEW."ContractId" AND r."Purpose"=NEW."Purpose" AND r."PayerPartyId"=NEW."SourcePartyId" AND r."AmountRial"=NEW."AmountRial"
              AND r."ContractStatus"='Active' AND NEW."ApprovalId"<>r."RequestId"
              AND NEW."CreatedAtUtc">=r."RequestedAtUtc" AND NEW."SourceKind"=CASE WHEN r."Purpose"='TenantMonthly' THEN 'Tenant' ELSE 'Organization' END
              AND NEW."DestinationKind"='CharKhooneSettlement' AND NEW."Mode"='GatewayCollection'
              AND NOT EXISTS(SELECT 1 FROM public.structured_monthly_collection_read older WHERE older."ContractId"=r."ContractId"
                AND older."Purpose"=r."Purpose" AND older."ContractMonthNumber"<r."ContractMonthNumber" AND older."AmountRial">0 AND older."PaidRial" IS NULL))
            THEN RAISE EXCEPTION 'Wrong exact structured monthly request' USING ERRCODE='23514'; END IF;
          ELSIF EXISTS(SELECT 1 FROM public.structured_monthly_collection_requests q WHERE q."Id"=NEW."InstructionId") THEN
            RAISE EXCEPTION 'Structured monthly request cannot execute as another route' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $claim_guard$;
        CREATE TRIGGER structured_monthly_collection_claim_guard BEFORE INSERT ON public.approved_payment_execution_claims
          FOR EACH ROW EXECUTE FUNCTION public.guard_structured_monthly_collection_claim();
        REVOKE ALL ON FUNCTION public.guard_structured_monthly_collection_claim() FROM PUBLIC;
        -- No provider, external transaction, ledger, outbox, balance or payout.
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.monthly_contract_route_guards WHERE "Route"='structured') OR
          EXISTS(SELECT 1 FROM public.structured_monthly_collection_requests) THEN
          RAISE EXCEPTION 'Cannot remove structured monthly collection route history'; END IF; END $$;
        DROP TRIGGER structured_monthly_collection_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_structured_monthly_collection_claim();
        DROP TRIGGER structured_monthly_collection_request_guard ON public.structured_monthly_collection_requests;
        DROP FUNCTION public.guard_structured_monthly_collection_request();
        DROP VIEW public.structured_monthly_collection_read;
        DROP TABLE public.structured_monthly_collection_requests;
        DROP FUNCTION public.structured_monthly_collection_request_id(uuid,integer,text);
        DROP TRIGGER reserve_structured_monthly_contract_route ON public.structured_contract_payer_terms;
        DROP TRIGGER reserve_legacy_monthly_contract_route ON public.monthly_obligations;
        DROP FUNCTION public.reserve_monthly_contract_route();
        DROP VIEW public.structured_collection_fenced_contracts;
        DROP TABLE public.monthly_contract_route_guards;
        DROP FUNCTION public.reject_monthly_contract_route_mutation();
        """);
}
