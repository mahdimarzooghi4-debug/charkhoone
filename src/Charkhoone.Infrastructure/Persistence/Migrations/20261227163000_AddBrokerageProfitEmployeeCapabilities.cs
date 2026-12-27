using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227163000_AddBrokerageProfitEmployeeCapabilities")]
public sealed class AddBrokerageProfitEmployeeCapabilities : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE public.brokerage_employee_profit_grants (
            "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
            "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
            "EmployeeUserId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "EmployeeSubject" text NOT NULL CHECK ("EmployeeSubject" ~ '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'),
            "EmployeeProvisioningId" uuid NOT NULL REFERENCES public.central_account_provisioning("Id") ON DELETE RESTRICT,
            "EmployeeMembershipUpdatedAtUtc" timestamptz NOT NULL,
            "ManagerUserId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "ManagerSubject" text NOT NULL CHECK ("ManagerSubject" ~ '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'),
            "ManagerProvisioningId" uuid NOT NULL REFERENCES public.central_account_provisioning("Id") ON DELETE RESTRICT,
            "ManagerMembershipUpdatedAtUtc" timestamptz NOT NULL,
            "Capability" text NOT NULL CHECK ("Capability" IN ('resources.read','profits.report','profits.request')),
            "AuthorizedAtUtc" timestamptz NOT NULL,
            "RevokedAtUtc" timestamptz,
            "RevokedBy" uuid REFERENCES public.users("Id") ON DELETE RESTRICT,
            CHECK ("EmployeeUserId"<>"ManagerUserId" AND "EmployeeSubject"<>"ManagerSubject" AND "EmployeeProvisioningId"<>"ManagerProvisioningId"),
            CHECK ("AuthorizedAtUtc">=GREATEST("EmployeeMembershipUpdatedAtUtc","ManagerMembershipUpdatedAtUtc")),
            CHECK (("RevokedAtUtc" IS NULL)=("RevokedBy" IS NULL)),
            CHECK ("RevokedAtUtc" IS NULL OR "RevokedAtUtc">="AuthorizedAtUtc")
        );
        CREATE UNIQUE INDEX uq_brokerage_employee_profit_active
            ON public.brokerage_employee_profit_grants("BrokerageId","EmployeeUserId","Capability") WHERE "RevokedAtUtc" IS NULL;
        CREATE INDEX ix_brokerage_employee_profit_history
            ON public.brokerage_employee_profit_grants("BrokerageId","EmployeeUserId","AuthorizedAtUtc");

        -- The exact provisioning identity and membership version are immutable.
        -- Current qualification is rechecked both on each API use and on the
        -- SQL report/request guard; neither agreement-read nor a staff role
        -- alone grants authority. Test and provider execution are separate.
        CREATE FUNCTION public.brokerage_profit_grant_scope_current(
            brokerage uuid, employee uuid, employee_subject text, employee_provisioning uuid, employee_version timestamptz,
            manager uuid, manager_subject text, manager_provisioning uuid, manager_version timestamptz)
            RETURNS boolean LANGUAGE sql STABLE SET search_path=pg_catalog,public AS $scope$
            SELECT EXISTS (
                SELECT 1 FROM public.brokerage_partners b
                JOIN public.brokerage_staff e ON e."BrokerageId"=b."Id"
                JOIN public.users eu ON eu."Id"=e."UserId"
                JOIN public.central_account_provisioning ep ON ep."Subject"::text=eu."OidcSubject"
                JOIN public.brokerage_staff m ON m."BrokerageId"=b."Id"
                JOIN public.users mu ON mu."Id"=m."UserId"
                JOIN public.central_account_provisioning mp ON mp."Subject"::text=mu."OidcSubject"
                WHERE b."Id"=brokerage AND b."IsActive"
                  AND e."UserId"=employee AND employee<>manager AND e."IsActive" AND e."Role" IN ('viewer','operations')
                  AND e."UpdatedAtUtc"=employee_version AND eu."OidcSubject"=employee_subject
                  AND ep."Id"=employee_provisioning AND ep."Category"='brokerage-staff' AND ep."BrokerageId"=b."Id"
                  AND ep."BankId" IS NULL AND ep."OrganizationId" IS NULL AND ep."State"='created' AND ep."ActivationState"='activated'
                  AND ep."ExpectedMobile" ~ '^09[0-9]{9}$'
                  AND m."UserId"=manager AND m."IsActive" AND m."Role"='manager'
                  AND m."UpdatedAtUtc"=manager_version AND mu."OidcSubject"=manager_subject
                  AND mp."Id"=manager_provisioning AND mp."Category"='brokerage-manager' AND mp."BrokerageId"=b."Id"
                  AND mp."BankId" IS NULL AND mp."OrganizationId" IS NULL AND mp."State"='created' AND mp."ActivationState"='activated'
                  AND mp."ExpectedMobile" ~ '^09[0-9]{9}$'
                  AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=ep."Subject" AND x."Id"<>ep."Id")
                  AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=mp."Subject" AND x."Id"<>mp."Id")
                  AND NOT EXISTS(SELECT 1 FROM public.brokerage_staff x WHERE x."UserId"=employee AND x."IsActive" AND x."BrokerageId"<>brokerage)
                  AND NOT EXISTS(SELECT 1 FROM public.brokerage_staff x WHERE x."UserId"=manager AND x."IsActive" AND x."BrokerageId"<>brokerage)
            );
        $scope$;
        CREATE FUNCTION public.brokerage_profit_employee_grant_current(brokerage uuid, employee uuid, capability text)
            RETURNS boolean LANGUAGE sql STABLE SET search_path=pg_catalog,public AS $current$
            SELECT EXISTS (
                SELECT 1 FROM public.brokerage_employee_profit_grants g
                WHERE g."BrokerageId"=brokerage AND g."EmployeeUserId"=employee AND g."Capability"=capability AND g."RevokedAtUtc" IS NULL
                  AND public.brokerage_profit_grant_scope_current(g."BrokerageId",g."EmployeeUserId",g."EmployeeSubject",g."EmployeeProvisioningId",g."EmployeeMembershipUpdatedAtUtc",
                      g."ManagerUserId",g."ManagerSubject",g."ManagerProvisioningId",g."ManagerMembershipUpdatedAtUtc")
            );
        $current$;
        REVOKE ALL ON FUNCTION public.brokerage_profit_grant_scope_current(uuid,uuid,text,uuid,timestamptz,uuid,text,uuid,timestamptz) FROM PUBLIC;
        REVOKE ALL ON FUNCTION public.brokerage_profit_employee_grant_current(uuid,uuid,text) FROM PUBLIC;

        CREATE FUNCTION public.guard_brokerage_employee_profit_grant() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $guard$
        BEGIN
          IF TG_OP='DELETE' THEN RAISE EXCEPTION 'Immutable brokerage employee grant history' USING ERRCODE='23514'; END IF;
          IF TG_OP='INSERT' THEN
            IF NEW."RevokedBy" IS NOT NULL OR NEW."RevokedAtUtc" IS NOT NULL OR NOT
              public.brokerage_profit_grant_scope_current(NEW."BrokerageId",NEW."EmployeeUserId",NEW."EmployeeSubject",NEW."EmployeeProvisioningId",NEW."EmployeeMembershipUpdatedAtUtc",
                  NEW."ManagerUserId",NEW."ManagerSubject",NEW."ManagerProvisioningId",NEW."ManagerMembershipUpdatedAtUtc")
            THEN RAISE EXCEPTION 'Employee or manager outside current brokerage scope' USING ERRCODE='23514'; END IF;
          ELSE
            IF OLD."RevokedAtUtc" IS NOT NULL OR NEW."RevokedAtUtc" IS NULL OR NEW."RevokedBy" IS NULL
               OR (to_jsonb(NEW)-'RevokedAtUtc'-'RevokedBy') IS DISTINCT FROM (to_jsonb(OLD)-'RevokedAtUtc'-'RevokedBy')
               OR NOT EXISTS(SELECT 1 FROM public.brokerage_partners b
                  JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id" JOIN public.users u ON u."Id"=s."UserId"
                  JOIN public.central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
                  WHERE b."Id"=OLD."BrokerageId" AND b."IsActive" AND s."UserId"=NEW."RevokedBy" AND s."Role"='manager' AND s."IsActive"
                    AND p."Category"='brokerage-manager' AND p."BrokerageId"=b."Id" AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
                    AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile" ~ '^09[0-9]{9}$'
                    AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                    AND NOT EXISTS(SELECT 1 FROM public.brokerage_staff x WHERE x."UserId"=s."UserId" AND x."IsActive" AND x."BrokerageId"<>b."Id"))
            THEN RAISE EXCEPTION 'Invalid grant revocation' USING ERRCODE='23514'; END IF;
          END IF;
          RETURN NEW;
        END; $guard$;
        CREATE TRIGGER brokerage_employee_profit_grant_guard BEFORE INSERT OR UPDATE OR DELETE ON public.brokerage_employee_profit_grants
            FOR EACH ROW EXECUTE FUNCTION public.guard_brokerage_employee_profit_grant();

        CREATE OR REPLACE FUNCTION public.guard_brokerage_monthly_profit_record() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $guard$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable brokerage reporting record' USING ERRCODE='23514'; END IF;
          IF TG_TABLE_NAME='brokerage_monthly_profit_reports' THEN
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_partners b JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
               WHERE b."Id"=NEW."BrokerageId" AND b."IsActive" AND s."UserId"=NEW."ReportedBy" AND s."Role"='manager' AND s."IsActive")
               AND NOT public.brokerage_profit_employee_grant_current(NEW."BrokerageId",NEW."ReportedBy",'profits.report')
            THEN RAISE EXCEPTION 'Report actor outside current brokerage scope' USING ERRCODE='23514'; END IF;
          ELSE
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_monthly_profit_reports r JOIN public.brokerage_partners b ON b."Id"=r."BrokerageId"
               WHERE r."Id"=NEW."ReportId" AND r."BrokerageId"=NEW."BrokerageId" AND r."ProfitRial">0
                 AND NEW."RequestedAtUtc">=r."ReportedAtUtc" AND b."IsActive"
                 AND (EXISTS(SELECT 1 FROM public.brokerage_staff s WHERE s."BrokerageId"=b."Id" AND s."UserId"=NEW."RequestedBy" AND s."Role"='manager' AND s."IsActive")
                   OR public.brokerage_profit_employee_grant_current(NEW."BrokerageId",NEW."RequestedBy",'profits.request')))
            THEN RAISE EXCEPTION 'Payment request outside current report scope' USING ERRCODE='23514'; END IF;
          END IF;
          RETURN NEW;
        END; $guard$;
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.brokerage_employee_profit_grants)
          THEN RAISE EXCEPTION 'Cannot remove brokerage employee grant history'; END IF; END $$;
        CREATE OR REPLACE FUNCTION public.guard_brokerage_monthly_profit_record() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $guard$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable brokerage reporting record' USING ERRCODE='23514'; END IF;
          IF TG_TABLE_NAME='brokerage_monthly_profit_reports' THEN
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_partners b JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
               WHERE b."Id"=NEW."BrokerageId" AND b."IsActive" AND s."UserId"=NEW."ReportedBy" AND s."Role"='manager' AND s."IsActive")
            THEN RAISE EXCEPTION 'Report actor outside current brokerage scope' USING ERRCODE='23514'; END IF;
          ELSE
            IF NOT EXISTS(SELECT 1 FROM public.brokerage_monthly_profit_reports r JOIN public.brokerage_partners b ON b."Id"=r."BrokerageId"
               JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
               WHERE r."Id"=NEW."ReportId" AND r."BrokerageId"=NEW."BrokerageId" AND r."ProfitRial">0
                 AND NEW."RequestedAtUtc">=r."ReportedAtUtc" AND b."IsActive" AND s."UserId"=NEW."RequestedBy" AND s."Role"='manager' AND s."IsActive")
            THEN RAISE EXCEPTION 'Payment request outside current report scope' USING ERRCODE='23514'; END IF;
          END IF;
          RETURN NEW;
        END; $guard$;
        DROP TRIGGER brokerage_employee_profit_grant_guard ON public.brokerage_employee_profit_grants;
        DROP FUNCTION public.guard_brokerage_employee_profit_grant();
        DROP FUNCTION public.brokerage_profit_employee_grant_current(uuid,uuid,text);
        DROP FUNCTION public.brokerage_profit_grant_scope_current(uuid,uuid,text,uuid,timestamptz,uuid,text,uuid,timestamptz);
        DROP TABLE public.brokerage_employee_profit_grants;
        """);
}
