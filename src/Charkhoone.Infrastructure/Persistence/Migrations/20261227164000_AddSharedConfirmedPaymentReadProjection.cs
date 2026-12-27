using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227164000_AddSharedConfirmedPaymentReadProjection")]
public sealed class AddSharedConfirmedPaymentReadProjection : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        -- The existing private confirmed evidence view checks exact provider
        -- result, execution key, balanced unreversed journal and outbox. The
        -- views below additionally establish role-specific scope. They do not
        -- create, reconcile, infer or authorize payments; manual receipts are
        -- deliberately absent. No source account/provider reference or PII.
        CREATE VIEW public.shared_confirmed_admin_payments WITH (security_barrier=true) AS
        SELECT p."InstructionId" AS "Id",p."ContractId",a."Id" AS "CaseReference",p."Purpose",p."SourceKind",
               p."DestinationKind",p."AmountRial",p."ConfirmedAtUtc"
        FROM public.brokerage_confirmed_approved_payment_evidence p
        LEFT JOIN public.lease_contracts l ON l."Id"=p."ContractId"
        LEFT JOIN public.credit_applications a ON a."Id"=l."CreditApplicationId" AND a."ApplicantUserId"=l."TenantUserId"
          AND a."BankLoanPlanId"=l."BankLoanPlanId" AND a."BankLoanPlanVersion"=l."BankLoanPlanVersion";

        -- Exact contract/case/plan context (not granted to portal runtime).
        -- No case association by name, phone, current plan lookup or plan id
        -- alone. The exact persisted accepted version must match both records.
        CREATE VIEW public.shared_confirmed_payment_case_context WITH (security_barrier=true) AS
        SELECT p.*,a."Id" AS "CaseId",l."TenantUserId",l."OwnerUserId",v."Id" AS "PlanVersionId",
               v."Scope" AS "PlanScope",d."Id" AS "CaseBankPartnerId"
        FROM public.brokerage_confirmed_approved_payment_evidence p
        JOIN public.lease_contracts l ON l."Id"=p."ContractId"
        JOIN public.credit_applications a ON a."Id"=l."CreditApplicationId" AND a."ApplicantUserId"=l."TenantUserId"
          AND a."BankLoanPlanId"=l."BankLoanPlanId" AND a."BankLoanPlanVersion"=l."BankLoanPlanVersion"
        JOIN public.bank_loan_plan_versions v ON v."PlanId"=l."BankLoanPlanId" AND v."Version"=l."BankLoanPlanVersion"
        JOIN public.central_bank_directory d ON d."BankId"=v."BankId";

        -- Organization-specific consent must have actually been captured for
        -- this customer, organization, exact version and immutable acceptance
        -- before confirmation. Historical own payment evidence is retained;
        -- the organization receives only its own consent reference, not the
        -- applicant, contract, account, national ID, mobile or roster identity.
        -- Multiple ambiguous matching historical consents fail closed.
        CREATE VIEW public.shared_confirmed_payment_organization_context WITH (security_barrier=true) AS
        SELECT c."InstructionId",c."CaseId",c."CaseBankPartnerId",c."ContractId",c."SourcePartyId" AS "OrganizationId",
               exact_consent."ConsentId",c."Purpose",c."SourceKind",c."DestinationKind",c."AmountRial",c."ConfirmedAtUtc"
        FROM public.shared_confirmed_payment_case_context c
        JOIN LATERAL (
            SELECT count(*) AS matches,(array_agg(s."Id" ORDER BY s."Id"))[1] AS "ConsentId"
            FROM public.organization_case_plan_consents s
            JOIN public.organization_plan_acceptances a ON a."Id"=s."AcceptanceId" AND a."OrganizationId"=s."OrganizationId"
              AND a."PlanVersionId"=s."PlanVersionId" AND a."OrganizationShareBps"=s."OrganizationShareBps"
            JOIN public.organization_beneficiary_account_consents ac ON ac."Id"=s."AccountConsentId" AND ac."RosterId"=s."RosterId"
              AND ac."UserId"=s."ApplicantUserId"
            JOIN public.organization_beneficiary_roster r ON r."Id"=s."RosterId" AND r."OrganizationId"=s."OrganizationId"
            WHERE s."ApplicationId"=c."CaseId" AND s."ApplicantUserId"=c."TenantUserId"
              AND s."OrganizationId"=c."SourcePartyId" AND s."PlanVersionId"=c."PlanVersionId"
              AND s."OrganizationShareBps">0 AND s."ConsentedAtUtc"<=c."ConfirmedAtUtc"
              AND (s."WithdrawnAtUtc" IS NULL OR s."WithdrawnAtUtc">c."ConfirmedAtUtc")
              AND a."AcceptedAtUtc"<=s."ConsentedAtUtc" AND (a."RevokedAtUtc" IS NULL OR a."RevokedAtUtc">s."ConsentedAtUtc")
              AND ac."ConsentedAtUtc"<=s."ConsentedAtUtc" AND ac."VerifiedUntilUtc">s."ConsentedAtUtc"
              AND (ac."RevokedAtUtc" IS NULL OR ac."RevokedAtUtc">s."ConsentedAtUtc")
              AND r."MobileDigest" IS NOT NULL AND (r."RevokedAtUtc" IS NULL OR r."RevokedAtUtc">s."ConsentedAtUtc")
        ) exact_consent ON exact_consent.matches=1
        WHERE c."Purpose"='OrganizationShare' AND c."SourceKind"='Organization'
          AND c."DestinationKind"='CharKhooneSettlement' AND c."PlanScope"='Organizational';

        CREATE VIEW public.shared_confirmed_organization_payments WITH (security_barrier=true) AS
        SELECT "OrganizationId","InstructionId" AS "Id",NULL::uuid AS "ContractId","ConsentId" AS "CaseReference",
               "Purpose","SourceKind","DestinationKind","AmountRial","ConfirmedAtUtc"
        FROM public.shared_confirmed_payment_organization_context;

        -- The bank needs an immutable accepted brokerage/plan binding and
        -- exact role-specific party identity on each case payment. A pooled
        -- brokerage-month return and membership revenue have no single bank
        -- scope. An organization share additionally needs exact consent proof
        -- above; the bank and organization then read the same instruction id.
        CREATE VIEW public.shared_confirmed_bank_payments WITH (security_barrier=true) AS
        SELECT b."BankPartnerId",c."InstructionId" AS "Id",c."ContractId",c."CaseId" AS "CaseReference",
              c."Purpose",c."SourceKind",c."DestinationKind",c."AmountRial",c."ConfirmedAtUtc"
        FROM public.shared_confirmed_payment_case_context c
        JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=c."CaseId"
          AND b."PlanVersionId"=c."PlanVersionId" AND b."BankPartnerId"=c."CaseBankPartnerId"
          AND b."AcceptedAtUtc"<=c."ConfirmedAtUtc"
        WHERE (c."Purpose" IN ('TenantContribution','TenantMonthly') AND c."SourceKind"='Tenant'
                 AND c."SourcePartyId"=c."TenantUserId" AND c."DestinationKind"='CharKhooneSettlement')
           OR (c."Purpose"='OrganizationShare' AND EXISTS (SELECT 1 FROM public.shared_confirmed_payment_organization_context o
                 WHERE o."InstructionId"=c."InstructionId" AND o."CaseId"=c."CaseId" AND o."CaseBankPartnerId"=b."BankPartnerId"))
           OR (c."Purpose"='BankFunding' AND c."SourceKind"='Bank' AND c."SourcePartyId"=b."BankPartnerId"
                 AND c."DestinationKind"='Brokerage' AND c."DestinationPartyId"=b."BrokerageId")
           OR (c."Purpose"='OwnerPayout' AND c."SourceKind"='CharKhooneSettlement' AND c."DestinationKind"='Owner'
                 AND c."DestinationPartyId"=c."OwnerUserId")
           OR (c."Purpose"='BankRemittance' AND c."SourceKind"='CharKhooneSettlement' AND c."DestinationKind"='Bank'
                 AND c."DestinationPartyId"=b."BankPartnerId")
           OR (c."Purpose"='BrokeragePlacement' AND c."SourceKind"='CharKhooneSettlement' AND c."DestinationKind"='Brokerage'
                 AND c."DestinationPartyId"=b."BrokerageId")
           OR (c."Purpose"='BrokerageReturn' AND c."SourceKind"='Brokerage' AND c."SourcePartyId"=b."BrokerageId"
                 AND c."DestinationKind"='CharKhooneSettlement');
        -- No runtime privileges here; separate reviewed grants select only the
        -- three role-specific read views and never raw execution/account/ledger.
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP VIEW public.shared_confirmed_bank_payments;
        DROP VIEW public.shared_confirmed_organization_payments;
        DROP VIEW public.shared_confirmed_payment_organization_context;
        DROP VIEW public.shared_confirmed_payment_case_context;
        DROP VIEW public.shared_confirmed_admin_payments;
        """);
}
