using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Charkhoone.Infrastructure.Persistence.Migrations;
[DbContext(typeof(CharkhooneDbContext))]
[Migration("20261227176500_AddBoundInitialContributionRequests")]
public sealed class AddBoundInitialContributionRequests:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE VIEW public.bound_membership_confirmed_receipts WITH (security_barrier=true) AS
        SELECT p."Id" AS "PurchaseId",p."TenantUserId"
        FROM public.membership_purchase_snapshots p
        JOIN public.journal_entries j ON j."ReferenceType"='MembershipRevenueReceipt' AND j."ReferenceId"=p."Id"
        JOIN public.external_transactions e ON e."AggregateType"='MembershipPurchase' AND e."AggregateId"=p."Id"
          AND e."OperationType"='platform_membership_fee_receipt' AND e."Status"='Succeeded' AND e."Currency"='IRR' AND e."AmountRial"=p."FeeRial"
        WHERE p."FeeRial">0 AND e."CreatedAtUtc">=p."CapturedAtUtc" AND e."UpdatedAtUtc"=j."OccurredAtUtc"
          AND e."UpdatedAtUtc"<=j."PostedAtUtc" AND btrim(e."Provider")<>'' AND NULLIF(btrim(e."ExternalReference"),'') IS NOT NULL
          AND lower(e."Provider") NOT IN ('development-mock','unavailable','unconfigured')
          AND (CASE WHEN j."Description" IS JSON OBJECT THEN j."Description"::jsonb ELSE NULL END) @> jsonb_build_object('ReceiptId',e."Id",'Id',p."Id",'TenantUserId',p."TenantUserId",
               'FeeRial',p."FeeRial",'Provider',e."Provider",'ExternalReference',e."ExternalReference")
          AND j."ReversalOfJournalEntryId" IS NULL AND NOT EXISTS(SELECT 1 FROM public.journal_entries r WHERE r."ReversalOfJournalEntryId"=j."Id")
          AND NOT EXISTS(SELECT 1 FROM public.external_transactions x WHERE x."Id"<>e."Id" AND x."Status"='Succeeded' AND
             ((x."Provider"=e."Provider" AND x."ExternalReference"=e."ExternalReference") OR
              (x."AggregateType"='MembershipPurchase' AND x."AggregateId"=p."Id" AND x."OperationType"='platform_membership_fee_receipt')))
          AND (SELECT count(*) FROM public.journal_lines l WHERE l."JournalEntryId"=j."Id")=2
          AND EXISTS(SELECT 1 FROM public.journal_lines l JOIN public.ledger_accounts a ON a."Id"=l."LedgerAccountId"
            WHERE l."JournalEntryId"=j."Id" AND a."Code"='platform-revenue-membership' AND a."Currency"='IRR' AND l."DebitRial"=0 AND l."CreditRial"=p."FeeRial")
          AND EXISTS(SELECT 1 FROM public.journal_lines l JOIN public.ledger_accounts a ON a."Id"=l."LedgerAccountId"
            WHERE l."JournalEntryId"=j."Id" AND a."Code"='platform-revenue-receipts-clearing' AND a."Currency"='IRR' AND l."DebitRial"=p."FeeRial" AND l."CreditRial"=0);

        CREATE VIEW public.bound_initial_contribution_cases WITH (security_barrier=true) AS
        SELECT f."Id" AS "FundingAllocationId",approval."Id" AS "BankApprovalId",a."Id" AS "ApplicationId",c."Id" AS "ContractId",
            v."Id" AS "PlanVersionId",a."ApplicantUserId" AS "TenantUserId",bank."Id" AS "BankPartnerId",
            b."BrokerageId",b."RelationshipId",f."TenantContributionRial" AS "AmountRial",f."BankApprovedLoanRial",d."DecidedAtUtc"
        FROM public.credit_applications a
        JOIN public.lease_contracts c ON c."CreditApplicationId"=a."Id" AND c."TenantUserId"=a."ApplicantUserId"
        JOIN public.funding_allocations f ON f."CreditApplicationId"=a."Id" AND f."ContractId"=c."Id"
        JOIN public.bank_approvals approval ON approval."CreditApplicationId"=a."Id" AND approval."Provider"='manual-bank-review' AND approval."Status"='Approved'
        JOIN public.credit_eligibility_assessments eligibility ON eligibility."CreditApplicationId"=a."Id" AND eligibility."Status"='Valid'
        JOIN public.lease_contract_terms terms ON terms."ContractId"=c."Id"
        JOIN public.customer_intake_summaries intake ON intake.application_id=a."Id" AND intake.user_id=a."ApplicantUserId"
        JOIN public.bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
          AND v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion" AND v."PlanId"=f."BankLoanPlanId" AND v."Version"=f."BankLoanPlanVersion"
        JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id" AND b."PlanVersionId"=v."Id"
        JOIN public.bank_loan_plan_brokerage_bindings p ON p."PlanVersionId"=v."Id" AND p."BankPartnerId"=b."BankPartnerId" AND p."BrokerageId"=b."BrokerageId" AND p."RelationshipId"=b."RelationshipId"
        JOIN public.central_bank_directory bank ON bank."Id"=b."BankPartnerId" AND bank."BankId"=v."BankId" AND bank."BankId"=f."BankId"
        JOIN public.central_bank_brokerage_relationships r ON r."Id"=b."RelationshipId" AND r."BankPartnerId"=bank."Id" AND r."BrokerageId"=b."BrokerageId" AND r."RevokedAtUtc" IS NULL
        JOIN public.brokerage_partners brokerage ON brokerage."Id"=b."BrokerageId" AND brokerage."IsActive"
        JOIN public.bank_manual_review_decisions d ON d."ApprovalId"=approval."Id" AND d."ApplicationId"=a."Id" AND d."BankId"=bank."BankId"
          AND d."PlanId"=v."PlanId" AND d."PlanVersion"=v."Version" AND d."Decision"='Approved'
        JOIN public.bank_manual_review_references ref ON ref."Reference"=d."CorrelationReference" AND ref."ApprovalId"=approval."Id"
          AND ref."ApplicationId"=a."Id" AND ref."ApplicantId"=a."ApplicantUserId" AND ref."PlanRowId"=v."Id" AND ref."PlanId"=v."PlanId"
          AND ref."PlanVersion"=v."Version" AND ref."BankId"=bank."BankId" AND ref."NominationId"=d."NominationId" AND ref."ManagerId"=d."DecidedBy"
        JOIN public.central_bank_manager_nominations n ON n."Id"=d."NominationId" AND n."UserId"=d."DecidedBy" AND n."PartnerId"=bank."Id" AND n."CancelledAtUtc" IS NULL
        JOIN public.users manager ON manager."Id"=n."UserId"
        JOIN public.central_bank_manual_review_grants g ON g."NominationId"=n."Id" AND g."BankId"=bank."BankId" AND g."Subject"=manager."OidcSubject" AND g."RevokedAtUtc" IS NULL
        JOIN public.central_account_provisioning provision ON provision."Subject"::text=manager."OidcSubject" AND provision."Category"='bank-manager'
          AND provision."BankId"=bank."Id" AND provision."OrganizationId" IS NULL AND provision."BrokerageId" IS NULL AND provision."State"='created'
          AND provision."ActivationState"='activated' AND provision."ExpectedMobile" ~ '^09[0-9]{9}$'
        WHERE a."Status"='FundingPending' AND c."Status" IN ('Draft','AwaitingFunding') AND v."TermMonths"=12
          AND terms."Calendar"='Persian' AND terms."TermMonths"=12 AND btrim(terms."SourceReference")<>''
          AND f."TenantContributionRial">0 AND f."TenantContributionRial"=trunc(f."TenantContributionRial")
          AND f."BankApprovedLoanRial">0 AND f."BankApprovedLoanRial"=trunc(f."BankApprovedLoanRial")
          AND f."TenantContributionRial"+f."BankApprovedLoanRial"=f."FullDepositEquivalentRial"
          AND f."MaximumEligibleLoanRial">=f."BankApprovedLoanRial" AND f."MaximumEligibleLoanRial"=eligibility."MaximumEligibleLoanRial"
          AND approval."MaximumEligibleLoanRial"=f."MaximumEligibleLoanRial" AND d."MaximumEligibleLoanRial"=f."MaximumEligibleLoanRial" AND ref."MaximumEligibleLoanRial"=f."MaximumEligibleLoanRial"
          AND approval."ApprovedLoanRial"=f."BankApprovedLoanRial" AND d."ApprovedLoanRial"=f."BankApprovedLoanRial"
          AND terms."FullDepositEquivalentRial"=f."FullDepositEquivalentRial" AND eligibility."FullDepositEquivalentRial"=f."FullDepositEquivalentRial"
          AND eligibility."ExternalSubGrade"=ref."Grade" AND intake.bank_consent_revision=d."ConsentRevision" AND d."ConsentRevision"=ref."ConsentRevision"
          AND approval."ExternalReference"=d."DecisionReference" AND d."DecisionReference"=ref."Reference"
          AND d."DecisionSignature" ~ '^[0-9a-f]{64}$' AND ref."Signature" ~ '^[0-9a-f]{64}$' AND ref."ScopeDigest" ~ '^[0-9a-f]{64}$'
          AND d."DecidedAtUtc">=ref."IssuedAtUtc" AND d."DecidedAtUtc"<ref."ExpiresAtUtc"
          AND NOT EXISTS(SELECT 1 FROM public.bank_manual_review_references newer WHERE newer."ApprovalId"=approval."Id" AND newer."Generation">ref."Generation")
          AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=provision."Subject" AND x."Id"<>provision."Id")
          AND ((v."StructuredDetailsJson" IS NULL AND v."Scope"='Public') OR EXISTS(
             SELECT 1 FROM public.structured_contract_payer_terms h WHERE h."ContractId"=c."Id" AND h."ApplicationId"=a."Id" AND h."ApplicantUserId"=a."ApplicantUserId"
               AND h."PlanVersionId"=v."Id" AND h."PlanId"=v."PlanId" AND h."PlanVersion"=v."Version" AND h."BankPartnerId"=bank."Id"
               AND h."BankId"=v."BankId" AND h."BrokerageId"=b."BrokerageId" AND h."RelationshipId"=b."RelationshipId" AND h."Scope"=v."Scope"
               AND h."SourceReference"=terms."SourceReference" AND h."CapturedAtUtc"=terms."CapturedAtUtc"
               AND (SELECT count(*) FROM public.structured_contract_payer_months mm WHERE mm."ContractId"=h."ContractId")=12
               AND ((h."Scope"='Public' AND h."ConsentId" IS NULL AND h."OrganizationId" IS NULL AND h."AcceptanceId" IS NULL AND h."OrganizationShareBps"=0 AND h."TenantShareBps"=10000)
                 OR (h."Scope"='Organizational' AND EXISTS(SELECT 1 FROM public.organization_case_plan_consents s
                      JOIN public.organization_plan_acceptances o ON o."Id"=s."AcceptanceId" AND o."OrganizationId"=s."OrganizationId" AND o."PlanVersionId"=s."PlanVersionId"
                      WHERE s."Id"=h."ConsentId" AND s."OrganizationId"=h."OrganizationId" AND s."AcceptanceId"=h."AcceptanceId" AND s."ApplicantUserId"=a."ApplicantUserId"
                        AND s."ApplicationId"=a."Id" AND s."PlanVersionId"=v."Id" AND s."BoundAtUtc"=b."AcceptedAtUtc" AND s."WithdrawnAtUtc" IS NULL
                        AND s."OrganizationShareBps"=h."OrganizationShareBps" AND s."TenantShareBps"=h."TenantShareBps" AND o."OrganizationShareBps"=h."OrganizationShareBps")))))
          AND NOT EXISTS(SELECT 1 FROM public.bank_funding_legacy_overlap_evidence legacy WHERE legacy."FundingAllocationId"=f."Id")
          AND NOT EXISTS(SELECT 1 FROM public.tenant_contribution_fundings legacy WHERE legacy."FundingAllocationId"=f."Id")
          AND NOT EXISTS(SELECT 1 FROM public.tenant_contributions legacy WHERE legacy."ContractId"=c."Id");

        CREATE VIEW public.bound_initial_contribution_membership WITH (security_barrier=true) AS
        SELECT f."Id" AS "FundingAllocationId",a."ApplicantUserId" AS "TenantUserId",u."Id" AS "MembershipUsageId",u."PurchaseId",u."UsedAtUtc"
        FROM public.funding_allocations f JOIN public.credit_applications a ON a."Id"=f."CreditApplicationId"
        JOIN public.lease_contracts c ON c."Id"=f."ContractId" AND c."CreditApplicationId"=a."Id" AND c."TenantUserId"=a."ApplicantUserId"
        JOIN public.membership_usages u ON u."AllocationId"=f."Id" AND u."ApplicationId"=a."Id"
          AND u."ContractId"=c."Id" AND u."TenantUserId"=a."ApplicantUserId" AND u."ApprovedLoanRial"=f."BankApprovedLoanRial"
        JOIN public.membership_purchase_snapshots p ON p."Id"=u."PurchaseId" AND p."TenantUserId"=a."ApplicantUserId"
        JOIN public.bound_membership_confirmed_receipts e ON e."PurchaseId"=p."Id" AND e."TenantUserId"=p."TenantUserId"
        WHERE u."Slot"<=p."Uses" AND u."ApprovedLoanRial"<=p."CapRial" AND (SELECT count(*) FROM public.membership_usages slots WHERE slots."PurchaseId"=p."Id")<=p."Uses";

        CREATE TABLE public.bound_initial_contribution_requests (
          "Id" uuid PRIMARY KEY CHECK ("Id"<>'00000000-0000-0000-0000-000000000000'),
          "Purpose" varchar(32) NOT NULL CHECK ("Purpose"::text = ANY(ARRAY['TenantContribution'::text,'BrokeragePlacement'::text])),
          "FundingAllocationId" uuid NOT NULL REFERENCES public.funding_allocations("Id") ON DELETE RESTRICT,
          "BankApprovalId" uuid NOT NULL REFERENCES public.bank_approvals("Id") ON DELETE RESTRICT,
          "ApplicationId" uuid NOT NULL REFERENCES public.credit_applications("Id") ON DELETE RESTRICT,
          "ContractId" uuid NOT NULL REFERENCES public.lease_contracts("Id") ON DELETE RESTRICT,
          "PlanVersionId" uuid NOT NULL REFERENCES public.bank_loan_plan_versions("Id") ON DELETE RESTRICT,
          "TenantUserId" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
          "BankPartnerId" uuid NOT NULL REFERENCES public.central_bank_directory("Id") ON DELETE RESTRICT,
          "BrokerageId" uuid NOT NULL REFERENCES public.brokerage_partners("Id") ON DELETE RESTRICT,
          "RelationshipId" uuid NOT NULL REFERENCES public.central_bank_brokerage_relationships("Id") ON DELETE RESTRICT,
          "MembershipUsageId" uuid NOT NULL REFERENCES public.membership_usages("Id") ON DELETE RESTRICT,
          "AmountRial" numeric NOT NULL CHECK ("AmountRial">0 AND "AmountRial"=trunc("AmountRial") AND "AmountRial"::text NOT IN ('NaN','Infinity','-Infinity')),
          "CollectionRequestId" uuid UNIQUE REFERENCES public.bound_initial_contribution_requests("Id") ON DELETE RESTRICT,
          "SettlementPartyId" uuid,
          "RequestedBy" uuid NOT NULL REFERENCES public.users("Id") ON DELETE RESTRICT,
          "RequestedAtUtc" timestamptz NOT NULL,
          UNIQUE ("FundingAllocationId","Purpose"), UNIQUE ("ContractId","Purpose"),
          CHECK ("Id" <> "FundingAllocationId" AND "Id" <> "BankApprovalId" AND "Id" <> "ApplicationId" AND "Id" <> "ContractId" AND "Id" <> "MembershipUsageId"),
          CHECK (("Purpose"='TenantContribution' AND "RequestedBy"="TenantUserId" AND "CollectionRequestId" IS NULL AND "SettlementPartyId" IS NULL)
              OR ("Purpose"='BrokeragePlacement' AND "CollectionRequestId" IS NOT NULL AND "CollectionRequestId"<>"Id"
                 AND "SettlementPartyId" IS NOT NULL AND "SettlementPartyId"<>'00000000-0000-0000-0000-000000000000'))
        );
        CREATE VIEW public.bound_initial_contribution_receipts WITH (security_barrier=true) AS
        SELECT q."Id" AS "RequestId",q."FundingAllocationId",q."ContractId",q."Purpose",e."AmountRial",e."ConfirmedAtUtc",e."SourcePartyId",e."DestinationPartyId"
        FROM public.bound_initial_contribution_requests q
        JOIN public.brokerage_confirmed_approved_payment_evidence e ON e."InstructionId"=q."Id" AND e."ContractId"=q."ContractId"
          AND e."Purpose"=q."Purpose" AND e."AmountRial"=q."AmountRial" AND e."ConfirmedAtUtc">=q."RequestedAtUtc"
        WHERE (q."Purpose"='TenantContribution' AND e."SourceKind"='Tenant' AND e."SourcePartyId"=q."TenantUserId" AND e."DestinationKind"='CharKhooneSettlement')
           OR (q."Purpose"='BrokeragePlacement' AND e."SourceKind"='CharKhooneSettlement' AND e."SourcePartyId"=q."SettlementPartyId" AND e."DestinationKind"='Brokerage' AND e."DestinationPartyId"=q."BrokerageId");

        CREATE VIEW public.bound_initial_contribution_fence WITH (security_barrier=true) AS
        SELECT c."Id" AS "ContractId",a."Status" AS "ApplicationStatus"
        FROM public.lease_contracts c JOIN public.credit_applications a ON a."Id"=c."CreditApplicationId"
        WHERE EXISTS(SELECT 1 FROM public.credit_application_brokerage_bindings b WHERE b."ApplicationId"=a."Id")
          OR EXISTS(SELECT 1 FROM public.bank_loan_plan_versions v JOIN public.bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id"
              WHERE (v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion") OR (v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"));

        CREATE VIEW public.bound_initial_contribution_claim_keys WITH (security_barrier=true) AS
        SELECT "InstructionId","ContractId","Purpose" FROM public.approved_payment_execution_claims;

        CREATE FUNCTION public.bound_initial_contribution_request_is_current(q public.bound_initial_contribution_requests) RETURNS boolean
          LANGUAGE sql VOLATILE SET search_path=pg_catalog,public AS $current$
        SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_cases x JOIN public.bound_initial_contribution_membership membership
          ON membership."FundingAllocationId"=x."FundingAllocationId" AND membership."TenantUserId"=x."TenantUserId"
          WHERE x."FundingAllocationId"=q."FundingAllocationId" AND x."BankApprovalId"=q."BankApprovalId" AND x."ApplicationId"=q."ApplicationId"
            AND x."ContractId"=q."ContractId" AND x."PlanVersionId"=q."PlanVersionId" AND x."TenantUserId"=q."TenantUserId"
            AND x."BankPartnerId"=q."BankPartnerId" AND x."BrokerageId"=q."BrokerageId" AND x."RelationshipId"=q."RelationshipId"
            AND x."AmountRial"=q."AmountRial" AND membership."MembershipUsageId"=q."MembershipUsageId"
            AND membership."UsedAtUtc">=x."DecidedAtUtc" AND membership."UsedAtUtc"<=q."RequestedAtUtc"
            AND NOT EXISTS(SELECT 1 FROM public.bound_initial_contribution_claim_keys cl WHERE cl."ContractId"=q."ContractId" AND cl."Purpose"=q."Purpose" AND cl."InstructionId"<>q."Id")
            AND ((q."Purpose"='TenantContribution' AND q."RequestedBy"=q."TenantUserId") OR
                (q."Purpose"='BrokeragePlacement' AND EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests collection
                    JOIN public.bound_initial_contribution_receipts receipt ON receipt."RequestId"=collection."Id"
                    WHERE collection."Id"=q."CollectionRequestId" AND collection."Purpose"='TenantContribution'
                      AND collection."FundingAllocationId"=q."FundingAllocationId" AND collection."ContractId"=q."ContractId" AND collection."TenantUserId"=q."TenantUserId"
                      AND collection."AmountRial"=q."AmountRial" AND collection."BrokerageId"=q."BrokerageId" AND collection."MembershipUsageId"=q."MembershipUsageId"
                      AND receipt."DestinationPartyId"=q."SettlementPartyId" AND receipt."ConfirmedAtUtc"<=q."RequestedAtUtc"))));
        $current$;
        REVOKE ALL ON FUNCTION public.bound_initial_contribution_request_is_current(public.bound_initial_contribution_requests) FROM PUBLIC;

        CREATE FUNCTION public.guard_bound_initial_contribution_request() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $request$
        BEGIN
          IF TG_OP<>'INSERT' THEN RAISE EXCEPTION 'Immutable initial contribution request' USING ERRCODE='23514'; END IF;
          PERFORM 1 FROM public.credit_applications a WHERE a."Id"=NEW."ApplicationId" FOR UPDATE;
          PERFORM 1 FROM public.central_bank_directory b WHERE b."Id"=NEW."BankPartnerId" FOR UPDATE;
          PERFORM 1 FROM public.brokerage_partners b WHERE b."Id"=NEW."BrokerageId" FOR SHARE;
          PERFORM pg_advisory_xact_lock(hashtextextended('membership-use:'||m."PurchaseId"::text,0))
              FROM public.bound_initial_contribution_membership m WHERE m."MembershipUsageId"=NEW."MembershipUsageId";
          IF NEW."Id"<>encode(substring(sha256(convert_to('ck-bound-initial-contribution-v1:'||NEW."FundingAllocationId"::text||':'||NEW."Purpose",'UTF8')) from 1 for 16),'hex')::uuid
            OR NOT public.bound_initial_contribution_request_is_current(NEW::public.bound_initial_contribution_requests)
            OR EXISTS(SELECT 1 FROM public.bound_initial_contribution_claim_keys cl WHERE cl."InstructionId"=NEW."Id")
          THEN RAISE EXCEPTION 'Initial contribution request outside exact signed scope' USING ERRCODE='23514'; END IF;
          RETURN NEW;
        END; $request$;
        REVOKE ALL ON FUNCTION public.guard_bound_initial_contribution_request() FROM PUBLIC;
        CREATE TRIGGER bound_initial_contribution_request_guard BEFORE INSERT OR UPDATE OR DELETE
          ON public.bound_initial_contribution_requests FOR EACH ROW EXECUTE FUNCTION public.guard_bound_initial_contribution_request();

        CREATE FUNCTION public.guard_bound_initial_contribution_claim() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $claim$
        BEGIN
          IF EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests q WHERE q."Id"=NEW."InstructionId")
             OR (NEW."Purpose" IN ('TenantContribution','BrokeragePlacement') AND EXISTS(
                 SELECT 1 FROM public.bound_initial_contribution_fence f WHERE f."ContractId"=NEW."ContractId"
                    AND (NEW."Purpose"='TenantContribution' OR f."ApplicationStatus"='FundingPending'))) THEN
            PERFORM 1 FROM public.bound_initial_contribution_requests q JOIN public.credit_applications a ON a."Id"=q."ApplicationId"
                WHERE q."Id"=NEW."InstructionId" FOR UPDATE OF a;
            PERFORM 1 FROM public.bound_initial_contribution_requests q JOIN public.central_bank_directory b ON b."Id"=q."BankPartnerId"
                WHERE q."Id"=NEW."InstructionId" FOR UPDATE OF b;
            PERFORM 1 FROM public.bound_initial_contribution_requests q JOIN public.brokerage_partners b ON b."Id"=q."BrokerageId"
                WHERE q."Id"=NEW."InstructionId" FOR SHARE OF b;
            PERFORM pg_advisory_xact_lock(hashtextextended('membership-use:'||m."PurchaseId"::text,0))
                FROM public.bound_initial_contribution_requests q JOIN public.bound_initial_contribution_membership m ON m."MembershipUsageId"=q."MembershipUsageId"
                WHERE q."Id"=NEW."InstructionId";
            IF NOT EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests q WHERE q."Id"=NEW."InstructionId"
                AND q."Purpose"=NEW."Purpose" AND q."ContractId"=NEW."ContractId" AND q."AmountRial"=NEW."AmountRial" AND NEW."Currency"='IRR'
                AND NEW."ApprovalId" NOT IN(q."Id",q."BankApprovalId",q."FundingAllocationId",q."MembershipUsageId")
                AND ((q."Purpose"='TenantContribution' AND NEW."SourceKind"='Tenant' AND NEW."SourcePartyId"=q."TenantUserId"
                       AND NEW."DestinationKind"='CharKhooneSettlement' AND NEW."Mode"='GatewayCollection')
                  OR (q."Purpose"='BrokeragePlacement' AND NEW."SourceKind"='CharKhooneSettlement' AND NEW."SourcePartyId"=q."SettlementPartyId"
                       AND NEW."DestinationKind"='Brokerage' AND NEW."DestinationPartyId"=q."BrokerageId" AND NEW."Mode"='AuthorizedTransfer'))
                AND public.bound_initial_contribution_request_is_current(q))
            THEN RAISE EXCEPTION 'Bound initial contribution requires exact canonical request' USING ERRCODE='23514'; END IF;
          END IF;
          RETURN NEW;
        END; $claim$;
        REVOKE ALL ON FUNCTION public.guard_bound_initial_contribution_claim() FROM PUBLIC;
        CREATE TRIGGER approved_bound_initial_contribution_claim_guard BEFORE INSERT
          ON public.approved_payment_execution_claims FOR EACH ROW EXECUTE FUNCTION public.guard_bound_initial_contribution_claim();

        -- Reverse direction: a cooperating legacy writer cannot introduce a
        -- second financial path after the canonical contribution request exists.
        CREATE FUNCTION public.guard_legacy_bound_initial_contribution_overlap() RETURNS trigger
          LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,public AS $legacy$
        DECLARE allocation uuid;
        BEGIN
          IF TG_TABLE_NAME IN ('tenant_contribution_fundings','fund_principal_freezes') THEN allocation=NEW."FundingAllocationId";
          ELSIF TG_TABLE_NAME='manual_payment_evidence' THEN allocation=NEW."BankFundingAllocationId";
          ELSE SELECT f."Id" INTO allocation FROM public.funding_allocations f WHERE f."ContractId"=NEW."ContractId"; END IF;
          IF allocation IS NOT NULL THEN
            PERFORM 1 FROM public.funding_allocations f JOIN public.credit_applications a ON a."Id"=f."CreditApplicationId"
               WHERE f."Id"=allocation FOR UPDATE OF a;
            IF EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests q WHERE q."FundingAllocationId"=allocation)
            THEN RAISE EXCEPTION 'Cannot overlap canonical initial contribution and legacy financial records' USING ERRCODE='23514'; END IF;
          END IF;
          RETURN NEW;
        END; $legacy$;
        REVOKE ALL ON FUNCTION public.guard_legacy_bound_initial_contribution_overlap() FROM PUBLIC;
        CREATE TRIGGER legacy_bound_contribution_funding_guard BEFORE INSERT ON public.tenant_contribution_fundings
          FOR EACH ROW EXECUTE FUNCTION public.guard_legacy_bound_initial_contribution_overlap();
        CREATE TRIGGER legacy_bound_contribution_balance_guard BEFORE INSERT ON public.tenant_contributions
          FOR EACH ROW EXECUTE FUNCTION public.guard_legacy_bound_initial_contribution_overlap();
        CREATE TRIGGER legacy_bound_principal_freeze_guard BEFORE INSERT ON public.fund_principal_freezes
          FOR EACH ROW EXECUTE FUNCTION public.guard_legacy_bound_initial_contribution_overlap();
        CREATE TRIGGER legacy_bound_frozen_principal_guard BEFORE INSERT ON public.frozen_principals
          FOR EACH ROW EXECUTE FUNCTION public.guard_legacy_bound_initial_contribution_overlap();
        CREATE TRIGGER legacy_bound_manual_evidence_guard BEFORE INSERT ON public.manual_payment_evidence
          FOR EACH ROW EXECUTE FUNCTION public.guard_legacy_bound_initial_contribution_overlap();
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests) THEN RAISE EXCEPTION 'Cannot remove initial contribution history'; END IF; END $$;
        DROP TRIGGER legacy_bound_manual_evidence_guard ON public.manual_payment_evidence;
        DROP TRIGGER legacy_bound_frozen_principal_guard ON public.frozen_principals;
        DROP TRIGGER legacy_bound_principal_freeze_guard ON public.fund_principal_freezes;
        DROP TRIGGER legacy_bound_contribution_balance_guard ON public.tenant_contributions;
        DROP TRIGGER legacy_bound_contribution_funding_guard ON public.tenant_contribution_fundings;
        DROP FUNCTION public.guard_legacy_bound_initial_contribution_overlap();
        DROP TRIGGER approved_bound_initial_contribution_claim_guard ON public.approved_payment_execution_claims;
        DROP FUNCTION public.guard_bound_initial_contribution_claim();
        DROP TRIGGER bound_initial_contribution_request_guard ON public.bound_initial_contribution_requests;
        DROP FUNCTION public.guard_bound_initial_contribution_request();
        DROP FUNCTION public.bound_initial_contribution_request_is_current(public.bound_initial_contribution_requests);
        DROP VIEW public.bound_initial_contribution_claim_keys;
        DROP VIEW public.bound_initial_contribution_fence;
        DROP VIEW public.bound_initial_contribution_receipts;
        DROP TABLE public.bound_initial_contribution_requests;
        DROP VIEW public.bound_initial_contribution_membership;
        DROP VIEW public.bound_initial_contribution_cases;
        DROP VIEW public.bound_membership_confirmed_receipts;
        """);
}
