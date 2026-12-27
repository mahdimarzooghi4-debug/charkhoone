using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227146000_AddProviderPaymentAccountBindings")]
public sealed class AddProviderPaymentAccountBindings:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE public.provider_payment_account_registry_key (
            "Singleton" boolean PRIMARY KEY CHECK ("Singleton"),
            "Fingerprint" bytea NOT NULL CHECK (octet_length("Fingerprint")=32)
        );
        CREATE TABLE public.provider_payment_accounts (
            "Id" uuid PRIMARY KEY CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
            "Provider" varchar(128) NOT NULL,
            "AccountDigest" bytea NOT NULL CHECK (octet_length("AccountDigest")=32),
            "PartyKind" varchar(40) NOT NULL,
            "PartyId" uuid NOT NULL CHECK ("PartyId" <> '00000000-0000-0000-0000-000000000000'),
            "CreatedAtUtc" timestamptz NOT NULL,
            UNIQUE ("Provider","AccountDigest"),
            CONSTRAINT ck_provider_payment_account_party CHECK ("PartyKind"::text IN ('Tenant','Organization','Bank','Brokerage','Owner','CharKhooneSettlement','CharKhooneRevenue')),
            CONSTRAINT ck_provider_payment_account_provider CHECK ("Provider" ~ '^[A-Za-z0-9._-]{1,128}$' AND lower("Provider") NOT IN ('unavailable','development-mock'))
        );
        CREATE TABLE public.provider_payment_account_bindings (
            "Id" uuid PRIMARY KEY CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'),
            "AccountId" uuid NOT NULL REFERENCES public.provider_payment_accounts("Id") ON DELETE RESTRICT,
            "AuthorizationId" uuid NOT NULL UNIQUE CHECK ("AuthorizationId" <> '00000000-0000-0000-0000-000000000000'),
            "Use" varchar(40) NOT NULL,
            "ProviderQueryDigest" bytea NOT NULL UNIQUE CHECK (octet_length("ProviderQueryDigest")=32),
            "ProviderProofDigest" bytea NOT NULL UNIQUE CHECK (octet_length("ProviderProofDigest")=32),
            "VerifiedAtUtc" timestamptz NOT NULL,
            "ExpiresAtUtc" timestamptz NOT NULL,
            "RecordedAtUtc" timestamptz NOT NULL,
            "RevocationDecisionId" uuid NULL UNIQUE,
            "RevokedAtUtc" timestamptz NULL,
            CONSTRAINT ck_provider_payment_binding_use CHECK ("Use"::text IN ('CollectionPayer','CollectionMerchant','TransferDebit','TransferCredit')),
            CONSTRAINT ck_provider_payment_binding_validity CHECK ("VerifiedAtUtc"<="RecordedAtUtc" AND "RecordedAtUtc"<"ExpiresAtUtc"),
            CONSTRAINT ck_provider_payment_binding_revocation CHECK (
                ("RevocationDecisionId" IS NULL AND "RevokedAtUtc" IS NULL) OR
                ("RevocationDecisionId" IS NOT NULL AND "RevocationDecisionId"<>'00000000-0000-0000-0000-000000000000' AND
                 "RevokedAtUtc" IS NOT NULL AND "RevokedAtUtc">="RecordedAtUtc"))
        );
        CREATE INDEX ix_provider_payment_account_binding_account ON public.provider_payment_account_bindings("AccountId");
        -- Immutable ownership and purpose-specific key identity: even an
        -- accidentally broad DML grant cannot silently merge account owners,
        -- rotate the registry key or convert revenue into a settlement account.
        CREATE FUNCTION public.guard_provider_payment_account_identity() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog, public AS $provider_account_identity$
        BEGIN
          RAISE EXCEPTION 'Verified provider account ownership and registry key are immutable' USING ERRCODE='23514';
        END; $provider_account_identity$;
        CREATE TRIGGER provider_payment_account_identity_guard BEFORE UPDATE OR DELETE
          ON public.provider_payment_accounts FOR EACH ROW EXECUTE FUNCTION public.guard_provider_payment_account_identity();
        CREATE TRIGGER provider_payment_account_registry_key_guard BEFORE UPDATE OR DELETE
          ON public.provider_payment_account_registry_key FOR EACH ROW EXECUTE FUNCTION public.guard_provider_payment_account_identity();

        CREATE FUNCTION public.guard_provider_payment_account_binding() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog, public AS $provider_account_binding$
        DECLARE owner_kind varchar(40);
        BEGIN
          IF TG_OP='DELETE' THEN
            RAISE EXCEPTION 'Verified provider account binding is immutable' USING ERRCODE='23514';
          END IF;
          IF TG_OP='INSERT' THEN
            SELECT "PartyKind" INTO owner_kind FROM public.provider_payment_accounts WHERE "Id"=NEW."AccountId";
            IF owner_kind IS NULL OR NOT (
                 (owner_kind IN ('Tenant','Organization') AND NEW."Use"='CollectionPayer') OR
                 (owner_kind IN ('CharKhooneRevenue','CharKhooneSettlement') AND NEW."Use"='CollectionMerchant') OR
                 (owner_kind IN ('CharKhooneSettlement','Bank','Brokerage') AND NEW."Use" IN ('TransferDebit','TransferCredit')) OR
                 (owner_kind='Owner' AND NEW."Use"='TransferCredit')) OR
                 NOT EXISTS(SELECT 1 FROM public.provider_payment_account_registry_key WHERE "Singleton"=true) OR
                 NEW."RevokedAtUtc" IS NOT NULL THEN
              RAISE EXCEPTION 'Provider account binding has invalid party/use or registry key' USING ERRCODE='23514';
            END IF;
            RETURN NEW;
          END IF;
          IF OLD."RevokedAtUtc" IS NOT NULL OR NEW."RevokedAtUtc" IS NULL OR
              ROW(OLD."Id",OLD."AccountId",OLD."AuthorizationId",OLD."Use",OLD."ProviderQueryDigest",OLD."ProviderProofDigest",
                  OLD."VerifiedAtUtc",OLD."ExpiresAtUtc",OLD."RecordedAtUtc") IS DISTINCT FROM
              ROW(NEW."Id",NEW."AccountId",NEW."AuthorizationId",NEW."Use",NEW."ProviderQueryDigest",NEW."ProviderProofDigest",
                  NEW."VerifiedAtUtc",NEW."ExpiresAtUtc",NEW."RecordedAtUtc") THEN
            RAISE EXCEPTION 'Provider account binding can only be revoked once' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $provider_account_binding$;
        CREATE TRIGGER provider_payment_account_binding_guard BEFORE INSERT OR UPDATE OR DELETE
          ON public.provider_payment_account_bindings FOR EACH ROW EXECUTE FUNCTION public.guard_provider_payment_account_binding();
        -- No new grants. No production verifier/authority, provider, worker or
        -- HTTP endpoint is enabled by this schema.
        """);

    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $provider_account_down$ BEGIN
          IF EXISTS(SELECT 1 FROM public.provider_payment_account_bindings) OR
             EXISTS(SELECT 1 FROM public.provider_payment_accounts) OR
             EXISTS(SELECT 1 FROM public.provider_payment_account_registry_key) THEN
            RAISE EXCEPTION 'Cannot remove verified provider account evidence history';
          END IF;
        END; $provider_account_down$;
        DROP TABLE public.provider_payment_account_bindings;
        DROP TABLE public.provider_payment_accounts;
        DROP TABLE public.provider_payment_account_registry_key;
        DROP FUNCTION public.guard_provider_payment_account_binding();
        DROP FUNCTION public.guard_provider_payment_account_identity();
        """);
}
