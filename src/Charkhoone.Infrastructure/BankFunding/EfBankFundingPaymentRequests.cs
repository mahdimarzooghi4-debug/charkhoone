using System.Globalization;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.BankFunding;

public sealed record BankFundingPaymentCandidate(
    Guid ApprovalId, Guid? RequestId, Guid BrokerageId, string BrokerageName, string AmountRial, string State);

// A manager's authenticated semantic instruction, not a transfer or provider
// approval. The existing signed review and immutable customer consent are
// independently revalidated; no caller supplies account, amount, or destination.
public sealed class EfBankFundingPaymentRequests(CharkhooneDbContext db, EfBankManualReview review, IConfiguration config, TimeProvider clock)
{
    public static bool Enabled(IConfiguration configuration) => configuration.GetValue<bool>("BankFundingRequests:Enabled")
        && configuration.GetValue<bool>("BankManualReview:BoundPlanReviewEnabled")
        && configuration.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")
        && EfBankManualReview.Enabled(configuration);

    private sealed class ManagerScope
    {
        public Guid NominationId { get; set; }
        public Guid ProvisioningId { get; set; }
        public string BankId { get; set; } = "";
    }

    private sealed class CanonicalRequest
    {
        public Guid Id { get; set; }
        public Guid BankApprovalId { get; set; }
        public Guid FundingAllocationId { get; set; }
        public Guid CreditApplicationId { get; set; }
        public Guid ContractId { get; set; }
        public Guid PlanVersionId { get; set; }
        public Guid BankPartnerId { get; set; }
        public Guid BrokerageId { get; set; }
        public Guid RelationshipId { get; set; }
        public Guid NominationId { get; set; }
        public Guid ManagerProvisioningId { get; set; }
        public Guid RequestedBy { get; set; }
        public string ConsentRevision { get; set; } = "";
        public string BankReference { get; set; } = "";
        public decimal AmountRial { get; set; }
        public DateTimeOffset RequestedAtUtc { get; set; }
    }

    public async Task<BankFundingPaymentCandidate?> ReadOrRequestAsync(Guid bank, Guid approvalId, Guid user, string subject, string phone, bool request, CancellationToken ct)
    {
        if (!Enabled(config) || !review.OperationalDecisionsReady() || bank == Guid.Empty || approvalId == Guid.Empty || user == Guid.Empty
            || !Guid.TryParseExact(subject, "D", out var sid) || sid == Guid.Empty || sid.ToString("D") != subject
            || phone.Length != 11 || !phone.StartsWith("09", StringComparison.Ordinal) || !phone.All(char.IsAsciiDigit)) return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Same lock order as bound manual review: case -> exact bank -> current brokerage.
        // Foreign approvals are excluded before acquiring the case lock.
        var appId = await db.Database.SqlQuery<Guid>($"""
            SELECT a."Id" AS "Value" FROM credit_applications a
            JOIN bank_approvals b ON b."CreditApplicationId"=a."Id"
            JOIN credit_application_brokerage_bindings p ON p."ApplicationId"=a."Id"
            WHERE b."Id"={approvalId} AND p."BankPartnerId"={bank} FOR UPDATE OF a
            """).SingleOrDefaultAsync(ct);
        if (appId == Guid.Empty) return null;
        if (await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={bank} FOR UPDATE
            """).SingleOrDefaultAsync(ct) == Guid.Empty) return null;

        var scope = await db.Database.SqlQuery<ManagerScope>($"""
            SELECT n."Id" AS "NominationId",p."Id" AS "ProvisioningId",b."BankId"
            FROM central_bank_manager_nominations n
            JOIN central_bank_directory b ON b."Id"=n."PartnerId"
            JOIN users u ON u."Id"=n."UserId"
            JOIN central_bank_manual_review_grants g ON g."NominationId"=n."Id"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE n."PartnerId"={bank} AND n."UserId"={user} AND u."OidcSubject"={subject}
                AND n."CancelledAtUtc" IS NULL AND g."RevokedAtUtc" IS NULL AND g."Subject"=u."OidcSubject" AND g."BankId"=b."BankId"
                AND p."Category"='bank-manager' AND p."BankId"=b."Id" AND p."ExpectedMobile"={phone}
                AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated'
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            """).SingleOrDefaultAsync(ct);
        if (scope is null || !EfBankManualReview.IsMappedBank(config, scope.BankId)) return null;
        var app = await db.CreditApplications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == appId && x.Status == CreditApplicationStatus.FundingPending, ct);
        if (app is null || app.BankLoanPlanId is null || string.IsNullOrWhiteSpace(app.BankLoanPlanVersion)) return null;
        var contract = await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(x => x.CreditApplicationId == app.Id &&
            x.TenantUserId == app.ApplicantUserId && x.BankLoanPlanId == app.BankLoanPlanId && x.BankLoanPlanVersion == app.BankLoanPlanVersion, ct);
        if (contract is null || contract.Status is not (LeaseContractStatus.Draft or LeaseContractStatus.AwaitingFunding)) return null;
        var approval = await db.BankApprovals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == approvalId && x.CreditApplicationId == app.Id
            && x.Provider == EfBankManualReview.ProviderName && x.Status == "Approved", ct);
        var allocation = await db.FundingAllocations.AsNoTracking().SingleOrDefaultAsync(x => x.CreditApplicationId == app.Id && x.ContractId == contract.Id, ct);
        var plan = await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(x => x.PlanId == app.BankLoanPlanId
            && x.Version == app.BankLoanPlanVersion && x.BankId == scope.BankId, ct);
        var eligibility = await db.CreditEligibilityAssessments.AsNoTracking().SingleOrDefaultAsync(x => x.CreditApplicationId == app.Id, ct);
        var terms = await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(x => x.ContractId == contract.Id, ct);
        var intake = await CustomerIntakeSummary.ReadAsync(db, app.Id, ct);
        if (approval is null || allocation is null || plan is null || eligibility is null || terms is null || intake is null
            || intake.UserId != app.ApplicantUserId || string.IsNullOrEmpty(intake.BankConsentRevision)
            || intake.BankConsentRevision != CustomerIntakeSummary.BankRevision(intake, app, eligibility, terms, plan)
            || eligibility.Status != "Valid" || string.IsNullOrWhiteSpace(eligibility.ExternalSubGrade)
            || eligibility.MaximumEligibleLoanRial is not > 0m || approval.MaximumEligibleLoanRial != eligibility.MaximumEligibleLoanRial
            || allocation.BankLoanPlanId != plan.PlanId || allocation.BankLoanPlanVersion != plan.Version || allocation.BankId != plan.BankId
            || allocation.MaximumEligibleLoanRial != eligibility.MaximumEligibleLoanRial || allocation.FullDepositEquivalentRial != eligibility.FullDepositEquivalentRial
            || allocation.FullDepositEquivalentRial != terms.FullDepositEquivalentRial
            || allocation.BankApprovedLoanRial <= 0m || allocation.BankApprovedLoanRial != decimal.Truncate(allocation.BankApprovedLoanRial)
            || allocation.BankApprovedLoanRial > allocation.MaximumEligibleLoanRial || allocation.BankApprovedLoanRial > allocation.FullDepositEquivalentRial
            || approval.ApprovedLoanRial != allocation.BankApprovedLoanRial || allocation.TenantContributionRial != allocation.FullDepositEquivalentRial-allocation.BankApprovedLoanRial
            || approval.ExternalReference is not {} reference || !EfBankManualReview.ValidReferenceCode(reference)
            || !await TermsMatchAsync(plan, contract, terms, eligibility, allocation, ct)) return null;

        var published = await BankPlanBrokerageBinding.ReadPublishedAsync(db, plan.Id, ct);
        var destination = await BankPlanBrokerageBinding.ReadForFundingAsync(db, contract.Id, allocation.Id, ct);
        if (published is null || destination is null || destination.BankPartnerId != bank || destination.PlanVersionId != plan.Id
            || destination.BrokerageId != published.BrokerageId || destination.RelationshipId != published.RelationshipId
            || published.BankPartnerId != bank || published.PlanVersionId != plan.Id
            || !await review.CanSubmitForPlanAsync(plan, contract.Id, EfBankManualReview.ProviderName, ct)
            || !await review.MatchesAppliedBoundDecisionAsync(plan, approval, allocation, app, eligibility, intake.BankConsentRevision, ct)) return null;

        // HMAC above verifies the persisted reference and signed decision.
        // Explicitly require the same current verified manager and nomination.
        if (!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM bank_manual_review_decisions d JOIN bank_manual_review_references r ON r."Reference"=d."CorrelationReference"
                WHERE d."ApprovalId"={approvalId} AND d."ApplicationId"={appId} AND d."NominationId"={scope.NominationId}
                    AND d."DecidedBy"={user} AND d."Decision"='Approved' AND d."ApprovedLoanRial"={allocation.BankApprovedLoanRial}
                    AND r."ManagerId"={user} AND r."ApplicantId"={app.ApplicantUserId} AND r."Reference"={reference}
                    AND r."PlanRowId"={plan.Id} AND r."ConsentRevision"={intake.BankConsentRevision}) AS "Value"
            """).SingleAsync(ct)) return null;

        // Legacy funding/freeze/documentary activity cannot be converted into
        // a new canonical payment, even if it is still pending or indeterminate.
        if (await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bank_funding_legacy_overlap_evidence WHERE "FundingAllocationId"={allocation.Id}) AS "Value"
            """).SingleAsync(ct)) return null;
        var existing = await db.Database.SqlQuery<CanonicalRequest>($"""
            SELECT "Id","BankApprovalId","FundingAllocationId","CreditApplicationId","ContractId","PlanVersionId",
                "BankPartnerId","BrokerageId","RelationshipId","NominationId","ManagerProvisioningId","RequestedBy","ConsentRevision","BankReference","AmountRial","RequestedAtUtc"
            FROM bank_funding_payment_requests WHERE "FundingAllocationId"={allocation.Id}
            """).SingleOrDefaultAsync(ct);
        var existingId = existing?.Id ?? Guid.Empty;
        if (await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bank_funding_payment_claim_keys
                WHERE "ContractId"={contract.Id} AND "InstructionId"<>{existingId}) AS "Value"
            """).SingleAsync(ct)) return null;
        if (existing is not null && (existing.BankApprovalId != approval.Id || existing.ContractId != contract.Id
            || existing.CreditApplicationId != app.Id || existing.PlanVersionId != plan.Id || existing.BankPartnerId != bank
            || existing.BrokerageId != destination.BrokerageId || existing.RelationshipId != destination.RelationshipId
            || existing.NominationId != scope.NominationId || existing.ManagerProvisioningId != scope.ProvisioningId || existing.RequestedBy != user
            || existing.BankReference != reference || existing.ConsentRevision != intake.BankConsentRevision || existing.AmountRial != allocation.BankApprovedLoanRial)) return null;
        if (existing is not null && !await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bank_funding_payment_requests q WHERE q."Id"={existing.Id}
                AND public.bank_funding_request_is_current(q)) AS "Value"
            """).SingleAsync(ct)) return null;
        var brokerage = await db.Database.SqlQuery<string>($"""
            SELECT "Name" AS "Value" FROM brokerage_partners WHERE "Id"={destination.BrokerageId} AND "IsActive" FOR SHARE
            """).SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(brokerage)) return null;
        Guid? requestId = existing?.Id;
        if (request && existing is null)
        {
            requestId = Guid.NewGuid();
            var now = clock.GetUtcNow();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO bank_funding_payment_requests ("Id","BankApprovalId","FundingAllocationId","CreditApplicationId","ContractId","PlanVersionId",
                    "BankPartnerId","BrokerageId","RelationshipId","NominationId","ManagerProvisioningId","RequestedBy","ConsentRevision","BankReference","AmountRial","RequestedAtUtc")
                VALUES ({requestId.Value},{approval.Id},{allocation.Id},{app.Id},{contract.Id},{plan.Id},
                    {bank},{destination.BrokerageId},{destination.RelationshipId},{scope.NominationId},{scope.ProvisioningId},{user},{intake.BankConsentRevision},{reference},{allocation.BankApprovedLoanRial},{now})
                """, ct);
            db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateType = "BankFundingPaymentRequest", AggregateId = requestId.Value,
                ActorId = $"user:{user:D}", Action = "bank_funding_payment_requested", Reason = "Signed exact pending bank funding request; no execution", OccurredAtUtc = now });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new(approval.Id, requestId, destination.BrokerageId, brokerage, allocation.BankApprovedLoanRial.ToString("0",CultureInfo.InvariantCulture),
            requestId is null ? "ReadyToRequest" : "PaymentRequested");
    }

    private async Task<bool> TermsMatchAsync(BankLoanPlanVersionRow plan, LeaseContractRow contract,
        LeaseContractTermsRow terms, CreditEligibilityAssessmentRow eligibility, FundingAllocationRow allocation, CancellationToken ct)
    {
        // Preserve the established 12-month legacy terms eligibility calculation.
        // A structured offer requires independently verified immutable
        // accepted public or organizational payer/schedule evidence, never the legacy calculation.
        if (plan.StructuredDetailsJson is not null)
        {
            if (!StructuredPublicPlanPolicy.UnderwritingEnabled(config,plan)) return false;
            var structured = await StructuredPublicPlanPolicy.ReadTrustedTermsAsync(db, plan, contract, ct);
            if (structured is null || !StructuredPublicPlanPolicy.MatchesEligibility(structured, eligibility)) return false;
            try
            {
                var min = decimal.Parse(structured.Plan.MinFinanceToman, CultureInfo.InvariantCulture)*10m;
                var rate = decimal.Parse(structured.Plan.AnnualRatePercent, CultureInfo.InvariantCulture);
                var interest = BankPlanFinancialPolicy.MonthlyBankInterest(allocation.BankApprovedLoanRial, rate);
                // Capacity was already checked under the bank lock before committing
                // this allocation; do not count this exact allocation twice.
                return allocation.BankApprovedLoanRial >= min && structured.Schedule.All(m=>m.BankInterestRial==interest);
            }
            catch (ArgumentException) { return false; }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
        }
        if (plan.Scope != BankLoanPlanScope.Public || plan.TermMonths != 12 || terms.TermMonths != 12 || terms.Calendar != "Persian"
            || string.IsNullOrWhiteSpace(terms.SourceReference) || terms.FullDepositEquivalentRial <= 0m
            || terms.FullDepositEquivalentRial != decimal.Truncate(terms.FullDepositEquivalentRial)) return false;
        try
        {
            if (FullDepositCalculator.Calculate(terms.CashDepositRial, terms.MonthlyRentRial) != terms.FullDepositEquivalentRial
                || CreditAllocationCalculator.CalculateMaximumLoan(terms.FullDepositEquivalentRial, eligibility.ExternalSubGrade!) != eligibility.MaximumEligibleLoanRial
                || CreditAllocationCalculator.CalculateTenantContribution(terms.FullDepositEquivalentRial, allocation.BankApprovedLoanRial) != allocation.TenantContributionRial)
                return false;
        }
        catch (ArgumentException) { return false; }
        var months = await db.LeaseContractScheduleMonths.AsNoTracking().Where(x => x.ContractId == contract.Id).OrderBy(x => x.ContractMonthNumber).ToListAsync(ct);
        return months.Count == 12 && months.Select((m,i) => m.ContractMonthNumber == i+1 && m.OwnerPaymentRial >= 0m && m.BankInterestRial >= 0m
            && m.OwnerPaymentRial == decimal.Truncate(m.OwnerPaymentRial) && m.BankInterestRial == decimal.Truncate(m.BankInterestRial)
            && (m.OwnerPaymentRial > 0m || m.BankInterestRial > 0m) && (i==0 || months[i-1].DueAtUtc < m.DueAtUtc)).All(x=>x);
    }
}
