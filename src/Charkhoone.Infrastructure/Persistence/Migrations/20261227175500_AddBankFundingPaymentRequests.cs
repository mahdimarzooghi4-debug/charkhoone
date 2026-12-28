using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227175500_AddBankFundingPaymentRequests")]
public sealed class AddBankFundingPaymentRequests : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE public.bank_funding_payment_requests (
            "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
            "BankApprovalId" uuid NOT NULL UNIQUE REFERENCES public.bank_approvals("Id") ON DELETE RESTRICT,
            "FundingAllocationId" uuid NOT NULL UNIQUE REFERENCES public.funding_allocations("Id") ON DELETE RESTRICT,
            "CreditApplicationId" uuid NOT NULL UNIQUE REFERENCES public.credit_applications("Id") ON DELETE RESTRICT,
            "ContractId" uuid NOT NULL UNIQUE REFERENCES public.lease_contracts("Id") ON DELETE RESTRICT,
            "PlanVersionId" uuid NOT NULL REFERENCES public.bank_loan_plan_versions("Id") ON DELETE RESTRICT,
            "BankPartnerId" uuid NOT NULL REFERENCES public.central_bank_directory("Id") ON DELETE RESTRICT,
            "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
            "RelationshipId" uuid NOT NULL REFERENCES public.central_bank_brokerage_relationships("Id") ON DELETE RESTRICT,
            "NominationId" uuid NOT NULL REFERENCES public.central_bank_manual_review_grants("NominationId") ON DELETE RESTRICT,
            "ManagerProvisioningId" uuid NOT NULL REFERENCES public.central_account_provisioning("Id") ON DELETE RESTRICT,
            "RequestedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
            "ConsentRevision" varchar(64) NOT NULL CHECK ("ConsentRevision" ~ '^[0-9a-f]{64}$'),
            "BankReference" varchar(37) NOT NULL REFERENCES public.bank_manual_review_references("Reference") ON DELETE RESTRICT,
            "AmountRial" numeric NOT NULL CHECK ("AmountRial">0 AND "AmountRial"=trunc("AmountRial") AND "AmountRial"::text NOT IN ('NaN','Infinity','-Infinity')),
            "RequestedAtUtc" timestamptz NOT NULL,
            CHECK ("Id" <> "BankApprovalId" AND "Id" <> "FundingAllocationId" AND "Id" <> "CreditApplicationId" AND "Id" <> "ContractId")
        );
        -- Narrow opaque detection only, not a financial or account read grant.
        CREATE VIEW public.bank_funding_legacy_overlap_evidence WITH (security_barrier=true) AS
          SELECT f."Id" AS "FundingAllocationId" FROM public.funding_allocations f
          WHERE EXISTS(SELECT 1 FROM public.fund_principal_freezes z WHERE z."FundingAllocationId"=f."Id")
             OR EXISTS(SELECT 1 FROM public.frozen_principals p WHERE p."ContractId"=f."ContractId")
             OR EXISTS(SELECT 1 FROM public.manual_payment_evidence e WHERE e."BankFundingAllocationId"=f."Id")
             OR EXISTS(SELECT 1 FROM public.external_transactions e WHERE e."AggregateId" IN (f."Id",f."ContractId",f."CreditApplicationId")
                   OR e."AggregateId" IN (SELECT b."Id" FROM public.bank_approvals b WHERE b."CreditApplicationId"=f."CreditApplicationId"))
             OR EXISTS(SELECT 1 FROM public.journal_entries j WHERE j."ReferenceId" IN (f."Id",f."ContractId",f."CreditApplicationId"));
        CREATE VIEW public.bank_funding_payment_claim_keys WITH (security_barrier=true) AS
          SELECT c."InstructionId",c."ContractId" FROM public.approved_payment_execution_claims c WHERE c."Purpose"='BankFunding';
        CREATE VIEW public.bank_funding_any_approved_instruction_keys WITH (security_barrier=true) AS
          SELECT c."InstructionId" FROM public.approved_payment_execution_claims c;

        -- The SQL layer rechecks immutable relational facts, not HMAC validity
        -- or a bank/provider mandate; the API recomputes the signed review and
        -- consent using the existing trusted key. Future execution authority
        -- must independently verify those and reserve actual funds.
        CREATE FUNCTION public.bank_funding_request_is_current(q public.bank_funding_payment_requests) RETURNS boolean
          LANGUAGE plpgsql VOLATILE SET search_path=pg_catalog,public AS $current$
        BEGIN
          RETURN EXISTS (
            SELECT 1 FROM public.credit_applications a
            JOIN public.lease_contracts c ON c."CreditApplicationId"=a."Id" AND c."TenantUserId"=a."ApplicantUserId"
            JOIN public.bank_approvals approval ON approval."CreditApplicationId"=a."Id"
            JOIN public.funding_allocations f ON f."CreditApplicationId"=a."Id" AND f."ContractId"=c."Id"
            JOIN public.bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
              AND v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion" AND v."PlanId"=f."BankLoanPlanId" AND v."Version"=f."BankLoanPlanVersion"
            JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id" AND b."PlanVersionId"=v."Id"
            JOIN public.bank_loan_plan_brokerage_bindings published ON published."PlanVersionId"=v."Id" AND published."RelationshipId"=b."RelationshipId"
              AND published."BankPartnerId"=b."BankPartnerId" AND published."BrokerageId"=b."BrokerageId"
            JOIN public.central_bank_directory bank ON bank."Id"=b."BankPartnerId" AND bank."BankId"=v."BankId" AND bank."BankId"=f."BankId"
            JOIN public.central_bank_brokerage_relationships relation ON relation."Id"=b."RelationshipId" AND relation."BankPartnerId"=bank."Id"
              AND relation."BrokerageId"=b."BrokerageId" AND relation."RevokedAtUtc" IS NULL
            JOIN public.brokerage_partners brokerage ON brokerage."Id"=b."BrokerageId" AND brokerage."IsActive"
            JOIN public.central_bank_manager_nominations n ON n."PartnerId"=bank."Id" AND n."CancelledAtUtc" IS NULL
            JOIN public.users manager ON manager."Id"=n."UserId"
            JOIN public.central_bank_manual_review_grants g ON g."NominationId"=n."Id" AND g."BankId"=bank."BankId"
              AND g."Subject"=manager."OidcSubject" AND g."RevokedAtUtc" IS NULL
            JOIN public.central_account_provisioning provision ON provision."Subject"::text=manager."OidcSubject"
              AND provision."Category"='bank-manager' AND provision."BankId"=bank."Id"
              AND provision."OrganizationId" IS NULL AND provision."BrokerageId" IS NULL
              AND provision."State"='created' AND provision."ActivationState"='activated' AND provision."ExpectedMobile" ~ '^09[0-9]{9}$'
            JOIN public.bank_manual_review_decisions d ON d."ApprovalId"=approval."Id" AND d."ApplicationId"=a."Id" AND d."NominationId"=n."Id"
              AND d."DecidedBy"=n."UserId" AND d."BankId"=bank."BankId" AND d."PlanId"=v."PlanId" AND d."PlanVersion"=v."Version"
            JOIN public.bank_manual_review_references ref ON ref."Reference"=d."CorrelationReference"
              AND ref."ApprovalId"=approval."Id" AND ref."ApplicationId"=a."Id" AND ref."ApplicantId"=a."ApplicantUserId"
              AND ref."NominationId"=n."Id" AND ref."ManagerId"=n."UserId" AND ref."BankId"=bank."BankId"
              AND ref."PlanRowId"=v."Id" AND ref."PlanId"=v."PlanId" AND ref."PlanVersion"=v."Version"
            JOIN public.credit_eligibility_assessments eligibility ON eligibility."CreditApplicationId"=a."Id"
            JOIN public.lease_contract_terms terms ON terms."ContractId"=c."Id"
            JOIN public.customer_intake_summaries intake ON intake.application_id=a."Id" AND intake.user_id=a."ApplicantUserId"
            WHERE a."Id"=q."CreditApplicationId" AND c."Id"=q."ContractId"
              AND a."Status"='FundingPending' AND c."Status" IN ('Draft','AwaitingFunding')
              AND approval."Id"=q."BankApprovalId" AND approval."Provider"='manual-bank-review' AND approval."Status"='Approved'
              AND f."Id"=q."FundingAllocationId" AND v."Id"=q."PlanVersionId" AND v."Scope" IN ('Public','Organizational')
              AND bank."Id"=q."BankPartnerId" AND brokerage."Id"=q."BrokerageId" AND relation."Id"=q."RelationshipId"
              AND n."Id"=q."NominationId" AND n."UserId"=q."RequestedBy" AND provision."Id"=q."ManagerProvisioningId"
              AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=provision."Subject" AND x."Id"<>provision."Id")
              AND NOT EXISTS(SELECT 1 FROM public.bank_manual_review_references x
                WHERE x."ApprovalId"=approval."Id" AND x."Generation">ref."Generation")
              AND intake.bank_consent_revision=q."ConsentRevision" AND d."ConsentRevision"=q."ConsentRevision" AND ref."ConsentRevision"=q."ConsentRevision"
              AND d."Decision"='Approved' AND d."DecisionSignature" ~ '^[0-9a-f]{64}$'
              AND ref."Signature" ~ '^[0-9a-f]{64}$' AND ref."ScopeDigest" ~ '^[0-9a-f]{64}$'
              AND d."DecisionReference"=q."BankReference" AND ref."Reference"=q."BankReference" AND approval."ExternalReference"=q."BankReference"
              AND d."DecidedAtUtc">=ref."IssuedAtUtc" AND d."DecidedAtUtc"<ref."ExpiresAtUtc"
              AND q."RequestedAtUtc">=d."DecidedAtUtc"
              AND approval."ApprovedLoanRial"=q."AmountRial" AND f."BankApprovedLoanRial"=q."AmountRial" AND d."ApprovedLoanRial"=q."AmountRial"
              AND eligibility."Status"='Valid' AND eligibility."ExternalSubGrade"=ref."Grade"
              AND eligibility."MaximumEligibleLoanRial"=approval."MaximumEligibleLoanRial" AND eligibility."MaximumEligibleLoanRial"=f."MaximumEligibleLoanRial"
              AND d."MaximumEligibleLoanRial"=f."MaximumEligibleLoanRial" AND ref."MaximumEligibleLoanRial"=f."MaximumEligibleLoanRial"
              AND eligibility."FullDepositEquivalentRial"=f."FullDepositEquivalentRial" AND terms."FullDepositEquivalentRial"=f."FullDepositEquivalentRial"
              AND terms."Calendar"='Persian' AND terms."TermMonths"=v."TermMonths" AND btrim(terms."SourceReference")<>''
              AND f."TenantContributionRial"+q."AmountRial"=f."FullDepositEquivalentRial" AND q."AmountRial"<=f."MaximumEligibleLoanRial"
              AND ((v."StructuredDetailsJson" IS NULL AND v."Scope"='Public') OR
                (v."StructuredDetailsJson" IS NOT NULL AND v."TermMonths"=12 AND EXISTS(
                  SELECT 1 FROM public.structured_contract_payer_terms h WHERE h."ContractId"=c."Id" AND h."ApplicationId"=a."Id"
                    AND h."ApplicantUserId"=a."ApplicantUserId" AND h."PlanVersionId"=v."Id" AND h."PlanId"=v."PlanId" AND h."PlanVersion"=v."Version"
                    AND h."BankPartnerId"=bank."Id" AND h."BankId"=v."BankId" AND h."BrokerageId"=b."BrokerageId" AND h."RelationshipId"=b."RelationshipId"
                    AND h."Scope"=v."Scope" AND h."SourceReference"=terms."SourceReference" AND h."CapturedAtUtc"=terms."CapturedAtUtc"
                    AND h."AnnualRatePercent"=v."StructuredDetailsJson"::jsonb->>'annualRatePercent'
                    AND q."AmountRial">=(v."StructuredDetailsJson"::jsonb->>'minFinanceToman')::numeric*10
                    AND f."MaximumEligibleLoanRial"<=(v."StructuredDetailsJson"::jsonb->>'maxFinanceToman')::numeric*10
                    AND (v."StructuredDetailsJson"::jsonb->'grades') ? eligibility."ExternalSubGrade"
                    AND (SELECT count(*) FROM public.structured_contract_payer_months mm WHERE mm."ContractId"=h."ContractId")=12
                    AND (SELECT count(*) FROM public.lease_contract_schedule_months sm WHERE sm."ContractId"=h."ContractId"
                          AND sm."BankInterestRial"=floor(q."AmountRial"*h."AnnualRatePercent"::numeric/100/12))=12
                    AND ((h."Scope"='Public' AND h."ConsentId" IS NULL AND h."OrganizationId" IS NULL AND h."AcceptanceId" IS NULL
                           AND h."OrganizationShareBps"=0 AND h."TenantShareBps"=10000)
                      OR (h."Scope"='Organizational' AND EXISTS(
                          SELECT 1 FROM public.organization_case_plan_consents s JOIN public.organization_plan_acceptances ac
                            ON ac."Id"=s."AcceptanceId" AND ac."OrganizationId"=s."OrganizationId" AND ac."PlanVersionId"=s."PlanVersionId"
                          JOIN public.bank_loan_plan_organizations o ON o."PlanVersionId"=s."PlanVersionId" AND o."OrganizationId"=s."OrganizationId"
                          WHERE s."Id"=h."ConsentId" AND s."OrganizationId"=h."OrganizationId" AND s."AcceptanceId"=h."AcceptanceId"
                            AND s."ApplicationId"=a."Id" AND s."ApplicantUserId"=a."ApplicantUserId" AND s."PlanVersionId"=v."Id"
                            AND s."BoundAtUtc"=b."AcceptedAtUtc" AND s."WithdrawnAtUtc" IS NULL
                            AND s."OrganizationShareBps"=h."OrganizationShareBps" AND s."TenantShareBps"=h."TenantShareBps"
                            AND ac."OrganizationShareBps"=h."OrganizationShareBps"))))))
              AND NOT EXISTS(SELECT 1 FROM public.bank_funding_legacy_overlap_evidence legacy WHERE legacy."FundingAllocationId"=f."Id")
              AND NOT EXISTS(SELECT 1 FROM public.bank_funding_payment_claim_keys claims WHERE claims."ContractId"=c."Id" AND claims."InstructionId"<>q."Id")
          );
        END; $current$;
        REVOKE ALL ON FUNCTION public.bank_funding_request_is_current(public.bank_funding_payment_requests) FROM PUBLIC;
        CREATE FUNCTION public.guard_bank_funding_payment_request() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $request$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable bank funding request' USING ERRCODE='23514'; END IF;
          PERFORM 1 FROM public.credit_applications a WHERE a."Id"=NEW."CreditApplicationId" FOR UPDATE;
          PERFORM 1 FROM public.central_bank_directory b WHERE b."Id"=NEW."BankPartnerId" FOR UPDATE;
          PERFORM 1 FROM public.brokerage_partners b WHERE b."Id"=NEW."BrokerageId" FOR SHARE;
          IF NOT public.bank_funding_request_is_current(NEW::public.bank_funding_payment_requests)
            OR EXISTS(SELECT 1 FROM public.bank_funding_any_approved_instruction_keys x WHERE x."InstructionId"=NEW."Id")
          THEN RAISE EXCEPTION 'Bank funding request outside exact signed scope' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END; $request$;
        CREATE TRIGGER bank_funding_payment_request_guard BEFORE INSERT OR UPDATE OR DELETE
          ON public.bank_funding_payment_requests FOR EACH ROW EXECUTE FUNCTION public.guard_bank_funding_payment_request();

        CREATE FUNCTION public.guard_approved_bank_funding_request_claim() RETURNS trigger
          LANGUAGE plpgsql SET search_path=pg_catalog,public AS $claim$
        BEGIN
          IF NEW."Purpose"='BankFunding' AND (
                EXISTS(SELECT 1 FROM public.bank_funding_payment_requests q WHERE q."Id"=NEW."InstructionId")
             OR EXISTS(SELECT 1 FROM public.lease_contracts c
                  JOIN public.credit_applications a ON a."Id"=c."CreditApplicationId"
                  JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id"
                  WHERE c."Id"=NEW."ContractId")
             OR EXISTS(SELECT 1 FROM public.lease_contracts c JOIN public.bank_loan_plan_versions v ON v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion"
                  JOIN public.bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id" WHERE c."Id"=NEW."ContractId")
             OR EXISTS(SELECT 1 FROM public.lease_contracts c JOIN public.credit_applications a ON a."Id"=c."CreditApplicationId"
                  JOIN public.bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
                  JOIN public.bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id" WHERE c."Id"=NEW."ContractId")) THEN
            -- Same cooperative lock order as the request and original review.
            PERFORM 1 FROM public.bank_funding_payment_requests q JOIN public.credit_applications a ON a."Id"=q."CreditApplicationId"
                WHERE q."Id"=NEW."InstructionId" FOR UPDATE OF a;
            PERFORM 1 FROM public.bank_funding_payment_requests q JOIN public.central_bank_directory b ON b."Id"=q."BankPartnerId"
                WHERE q."Id"=NEW."InstructionId" FOR UPDATE OF b;
            PERFORM 1 FROM public.bank_funding_payment_requests q JOIN public.brokerage_partners b ON b."Id"=q."BrokerageId"
                WHERE q."Id"=NEW."InstructionId" FOR SHARE OF b;
            IF NOT EXISTS(SELECT 1 FROM public.bank_funding_payment_requests q WHERE q."Id"=NEW."InstructionId"
                AND q."ContractId"=NEW."ContractId" AND q."BankPartnerId"=NEW."SourcePartyId" AND q."BrokerageId"=NEW."DestinationPartyId"
                AND q."AmountRial"=NEW."AmountRial" AND NEW."ApprovalId" NOT IN (q."Id",q."BankApprovalId",q."FundingAllocationId")
                AND NEW."Currency"='IRR' AND NEW."Mode"='AuthorizedTransfer'
                AND NEW."SourceKind"='Bank' AND NEW."DestinationKind"='Brokerage'
                AND public.bank_funding_request_is_current(q))
            THEN RAISE EXCEPTION 'Bound bank funding requires exact current canonical request' USING ERRCODE='23514'; END IF;
          ELSIF EXISTS(SELECT 1 FROM public.bank_funding_payment_requests q WHERE q."Id"=NEW."InstructionId") THEN
            RAISE EXCEPTION 'Bank funding request cannot execute as another purpose' USING ERRCODE='23514';
          END IF;
          RETURN NEW;
        END; $claim$;
        CREATE TRIGGER approved_bank_funding_request_claim_guard BEFORE INSERT
          ON public.approved_payment_execution_claims FOR EACH ROW EXECUTE FUNCTION public.guard_approved_bank_funding_request_claim();
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.bank_funding_payment_requests)
          THEN RAISE EXCEPTION 'Cannot remove bank funding request history'; END IF; END $$;
        DROP TRIGGER approved_bank_funding_request_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_approved_bank_funding_request_claim();
        DROP TRIGGER bank_funding_payment_request_guard ON public.bank_funding_payment_requests;
        DROP FUNCTION public.guard_bank_funding_payment_request();
        DROP FUNCTION public.bank_funding_request_is_current(public.bank_funding_payment_requests);
        DROP VIEW public.bank_funding_any_approved_instruction_keys;
        DROP VIEW public.bank_funding_payment_claim_keys;
        DROP VIEW public.bank_funding_legacy_overlap_evidence;
        DROP TABLE public.bank_funding_payment_requests;
        """);
}
