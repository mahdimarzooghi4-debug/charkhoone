using System.Text.Json;
using Charkhoone.Application.BankFunding;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Persistence.Models;
using Charkhoone.Infrastructure.Partners;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.BankFunding;

public sealed class EfBankFundingService(
    CharkhooneDbContext dbContext,
    IExternalBankApprovalAdapter bankAdapter,
    IExternalFundAdapter fundAdapter,
    EfBankManualReview? manualReview = null,
    BankApprovalAdapterSelection? bankSelection = null,
    IConfiguration? configuration = null) : IBankFundingService
{
    private const string AggregateType = "CreditApplication";

    public async Task<ProcessBankFundingResult> ProcessAsync(
        Guid applicationId,
        Guid applicantUserId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (applicationId == Guid.Empty)
        {
            throw new ArgumentException("Credit application id is required.", nameof(applicationId));
        }

        if (applicantUserId == Guid.Empty)
        {
            throw new ArgumentException("Applicant user id is required.", nameof(applicantUserId));
        }

        CreditApplicationRow application;
        CreditEligibilityAssessmentRow eligibility;
        LeaseContractRow contract;
        BankLoanPlanVersionRow plan;
        BankApprovalRow approval;
        IExternalBankApprovalAdapter selectedBankAdapter;
        FundingAllocationRow? allocation;
        bool requiresDestinationAwareFunding;

        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            application = await dbContext.CreditApplications
                .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {applicationId} AND \"ApplicantUserId\" = {applicantUserId} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken)
                ?? null!;

            if (application is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.NotFound, null);
            }

            contract = await dbContext.LeaseContracts
                .SingleOrDefaultAsync(x => x.CreditApplicationId == applicationId, cancellationToken)
                ?? null!;

            allocation = await dbContext.FundingAllocations
                .SingleOrDefaultAsync(x => x.CreditApplicationId == applicationId, cancellationToken);

            if (application.Status == CreditApplicationStatus.ApprovedFunded)
            {
                var principal = contract is null
                    ? null
                    : await dbContext.FrozenPrincipals
                        .SingleOrDefaultAsync(x => x.ContractId == contract.Id, cancellationToken);

                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    principal is not null && allocation is not null
                        ? ProcessBankFundingOutcome.AlreadyFunded
                        : ProcessBankFundingOutcome.InvalidState,
                    ToView(application, contract, allocation, principal));
            }

            if (!IsProcessableState(application.Status))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.InvalidState,
                    ToView(application, contract, allocation, null));
            }

            eligibility = await dbContext.CreditEligibilityAssessments
                .SingleOrDefaultAsync(x => x.CreditApplicationId == applicationId, cancellationToken)
                ?? null!;

            if (!IsUsableEligibility(eligibility) || contract is null
                || application.BankLoanPlanId is null
                || string.IsNullOrWhiteSpace(application.BankLoanPlanVersion)
                || contract.TenantUserId != applicantUserId
                || contract.BankLoanPlanId != application.BankLoanPlanId
                || !string.Equals(
                    contract.BankLoanPlanVersion,
                    application.BankLoanPlanVersion,
                    StringComparison.Ordinal)
                || !await MatchesTrustedContractSnapshotAsync(
                    contract.Id,
                    eligibility,
                    cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.InvalidState,
                    ToView(application, contract, allocation, null));
            }

            plan = await dbContext.BankLoanPlanVersions
                .SingleOrDefaultAsync(
                    x => x.PlanId == application.BankLoanPlanId.Value
                         && x.Version == application.BankLoanPlanVersion,
                    cancellationToken)
                ?? null!;

            if (plan is null || plan.TermMonths != BankLoanPlanVersion.RequiredTermMonths)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.InvalidState,
                    ToView(application, contract, allocation, null));
            }

            // A bound plan may enter only the separately opted-in signed manual
            // review path below. The legacy fund adapter has no verified brokerage
            // destination and must never be reached for such a plan, even on retry.
            var publishedDestination=await BankPlanBrokerageBinding.ReadPublishedAsync(dbContext,plan.Id,cancellationToken);
            requiresDestinationAwareFunding=configuration?.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")==true ||
                publishedDestination is not null;

            selectedBankAdapter=bankSelection?.ForBank(plan.BankId)??bankAdapter;
            var manual=selectedBankAdapter.Provider == EfBankManualReview.ProviderName;
            if(requiresDestinationAwareFunding && (publishedDestination is null || !manual))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.InvalidState,ToView(application,contract,allocation,null));
            }
            var intake=await CustomerIntakeSummary.ReadAsync(dbContext,applicationId,cancellationToken);
            if(intake is not null)
            {
                var trustedTerms=await dbContext.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(x=>x.ContractId==contract.Id,cancellationToken);
                if(intake.UserId!=applicantUserId || trustedTerms is null || intake.BankConsentRevision is null ||
                    intake.BankConsentRevision!=CustomerIntakeSummary.BankRevision(intake,application,eligibility,trustedTerms,plan) ||
                    selectedBankAdapter.Provider=="unconfigured")
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return new ProcessBankFundingResult(ProcessBankFundingOutcome.InvalidState,ToView(application,contract,allocation,null));
                }
            }

            // Manual review cannot globally admit another bank or an intake that
            // lacks explicit customer consent. Lock order is application -> bank.
            if (manual && (allocation is null || requiresDestinationAwareFunding) && (manualReview is null || intake is null ||
                !await manualReview.CanSubmitForPlanAsync(plan,contract.Id,selectedBankAdapter.Provider,cancellationToken)))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.InvalidState, ToView(application, contract, allocation, null));
            }

            approval = await dbContext.BankApprovals
                .SingleOrDefaultAsync(x => x.CreditApplicationId == applicationId, cancellationToken)
                ?? new BankApprovalRow
                {
                    Id = Guid.NewGuid(),
                    CreditApplicationId = applicationId,
                    Provider = selectedBankAdapter.Provider,
                    Status = BankApprovalDecisionStatus.Indeterminate.ToString(),
                    MaximumEligibleLoanRial = eligibility.MaximumEligibleLoanRial!.Value,
                    IdempotencyKey = $"bank-approval:{applicationId:D}:v1",
                    CreatedAtUtc = occurredAtUtc,
                    UpdatedAtUtc = occurredAtUtc,
                };

            // Do not switch an already-started bank approval between provider
            // modes. A committed allocation remains governed by the existing fund flow.
            if (allocation is null && dbContext.Entry(approval).State != EntityState.Detached &&
                (manual != (approval.Provider == EfBankManualReview.ProviderName)))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.Conflict, ToView(application, contract, allocation, null));
            }

            if (dbContext.Entry(approval).State != EntityState.Detached
                && approval.MaximumEligibleLoanRial != eligibility.MaximumEligibleLoanRial!.Value)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.Conflict,
                    ToView(application, contract, allocation, null));
            }

            if (allocation is not null
                && !AllocationMatchesTrustedState(
                    allocation,
                    application,
                    contract,
                    plan,
                    eligibility))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.Conflict,
                    ToView(application, contract, allocation, null));
            }

            // The previously applied signed decision and exact allocation remain
            // pending for a different execution authority; this replay creates no
            // freeze, transfer, journal, or additional approval.
            if (requiresDestinationAwareFunding && allocation is not null)
            {
                var ready=application.Status==CreditApplicationStatus.FundingPending &&
                    dbContext.Entry(approval).State!=EntityState.Detached &&
                    approval.Provider==EfBankManualReview.ProviderName && approval.Status==BankApprovalDecisionStatus.Approved.ToString() &&
                    approval.ApprovedLoanRial==allocation.BankApprovedLoanRial &&
                    intake?.BankConsentRevision is { } revision && manualReview is not null &&
                    await manualReview.MatchesAppliedBoundDecisionAsync(plan,approval,allocation,application,eligibility,revision,cancellationToken) &&
                    !await dbContext.FundPrincipalFreezes.AnyAsync(x=>x.FundingAllocationId==allocation.Id,cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(ready?ProcessBankFundingOutcome.AwaitingDestinationAwareFunding:
                    ProcessBankFundingOutcome.Conflict,ToView(application,contract,allocation,null));
            }

            if (dbContext.Entry(approval).State == EntityState.Detached)
            {
                dbContext.BankApprovals.Add(approval);
            }

            if (application.Status == CreditApplicationStatus.DecisionReady)
            {
                ApplyTransition(
                    application,
                    CreditApplicationStatus.BankApprovalPending,
                    $"bank:{plan.BankId}",
                    "Bank approval was requested for the selected loan-plan version.",
                    occurredAtUtc);
            }
            else if (application.Status == CreditApplicationStatus.ExternalCheckIndeterminate)
            {
                ApplyTransition(
                    application,
                    allocation is null
                        ? CreditApplicationStatus.BankApprovalPending
                        : CreditApplicationStatus.FundingPending,
                    "system:reconciliation",
                    allocation is null
                        ? "Bank approval reconciliation is being resumed."
                        : "Fund principal-freeze reconciliation is being resumed.",
                    occurredAtUtc);
            }

            if (application.Status == CreditApplicationStatus.FundingPending && allocation is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.InvalidState,
                    ToView(application, contract, null, null));
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        if (allocation is null)
        {
            var response = await selectedBankAdapter.CheckAsync(
                new BankApprovalRequest(
                    approval.Id,
                    applicationId,
                    application.ApplicantUserId,
                    plan.PlanId,
                    plan.Version,
                    plan.BankId,
                    eligibility.MaximumEligibleLoanRial!.Value),
                cancellationToken);

            var bankResult = await ApplyBankResultAsync(
                applicationId,
                applicantUserId,
                approval.Id,
                contract.Id,
                plan,
                eligibility,
                selectedBankAdapter,
                response,
                requiresDestinationAwareFunding,
                occurredAtUtc,
                cancellationToken);

            if (bankResult.Outcome != ProcessBankFundingOutcome.Funded)
            {
                return bankResult;
            }

            allocation = await dbContext.FundingAllocations
                .AsNoTracking()
                .SingleAsync(x => x.CreditApplicationId == applicationId, cancellationToken);
        }

        if (requiresDestinationAwareFunding)
            return new ProcessBankFundingResult(ProcessBankFundingOutcome.AwaitingDestinationAwareFunding,
                ToView(application,contract,allocation,null));

        return await FreezePrincipalAsync(
            applicationId,
            applicantUserId,
            contract.Id,
            allocation,
            occurredAtUtc,
            cancellationToken);
    }

    public async Task<bool> ApplyBoundManualDecisionAsync(Guid applicationId,Guid applicantUserId,Guid approvalId,
        Guid planVersionId,DateTimeOffset occurredAtUtc,CancellationToken cancellationToken=default)
    {
        if(dbContext.Database.CurrentTransaction is null||manualReview is null||bankSelection is null||
           applicationId==Guid.Empty||applicantUserId==Guid.Empty||approvalId==Guid.Empty||planVersionId==Guid.Empty||
           configuration is null||!configuration.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")||
           !configuration.GetValue<bool>("BankManualReview:BoundPlanReviewEnabled"))return false;

        // The enclosing review transaction already holds application and bank
        // directory locks and inserted the signed decision. Re-read everything
        // through the funding policy rather than trusting form inputs.
        var application=await dbContext.CreditApplications.FromSqlInterpolated(
            $"""SELECT * FROM credit_applications WHERE "Id"={applicationId} AND "ApplicantUserId"={applicantUserId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        if(application is null||application.Status!=CreditApplicationStatus.BankApprovalPending||
           await dbContext.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==applicationId,cancellationToken))return false;
        var approval=await dbContext.BankApprovals.SingleOrDefaultAsync(x=>x.Id==approvalId&&
            x.CreditApplicationId==applicationId&&x.Provider==EfBankManualReview.ProviderName&&x.Status=="Indeterminate",cancellationToken);
        var plan=await dbContext.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==planVersionId&&
            x.PlanId==application.BankLoanPlanId&&x.Version==application.BankLoanPlanVersion,cancellationToken);
        var contract=await dbContext.LeaseContracts.SingleOrDefaultAsync(x=>x.CreditApplicationId==applicationId&&
            x.TenantUserId==applicantUserId&&x.BankLoanPlanId==application.BankLoanPlanId&&x.BankLoanPlanVersion==application.BankLoanPlanVersion,cancellationToken);
        var eligibility=await dbContext.CreditEligibilityAssessments.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==applicationId,cancellationToken);
        if(approval is null||plan is null||(plan.StructuredDetailsJson is null&&plan.Scope!=BankLoanPlanScope.Public)||
           plan.TermMonths!=BankLoanPlanVersion.RequiredTermMonths||contract is null||eligibility is null||!IsUsableEligibility(eligibility)||
           approval.MaximumEligibleLoanRial!=eligibility.MaximumEligibleLoanRial||
           await BankPlanBrokerageBinding.ReadPublishedAsync(dbContext,planVersionId,cancellationToken) is null||
           !await MatchesTrustedContractSnapshotAsync(contract.Id,eligibility,cancellationToken))return false;

        var manual=bankSelection.ForBank(plan.BankId);
        if(manual.Provider!=EfBankManualReview.ProviderName||
           !await manualReview.CanSubmitForPlanAsync(plan,contract.Id,manual.Provider,cancellationToken))return false;
        var response=await manualReview.CurrentResponseAsync(new BankApprovalRequest(approvalId,applicationId,applicantUserId,
            plan.PlanId,plan.Version,plan.BankId,eligibility.MaximumEligibleLoanRial!.Value),cancellationToken);
        if(response.Status is not (BankApprovalDecisionStatus.Approved or BankApprovalDecisionStatus.Declined))return false;
        var result=await ApplyBankResultAsync(applicationId,applicantUserId,approvalId,contract.Id,plan,eligibility,manual,
            response,true,occurredAtUtc,cancellationToken,joinBoundDecisionTransaction:true);
        return (response.Status==BankApprovalDecisionStatus.Approved&&result.Outcome==ProcessBankFundingOutcome.AwaitingDestinationAwareFunding)||
            (response.Status==BankApprovalDecisionStatus.Declined&&result.Outcome==ProcessBankFundingOutcome.BankDeclined);
    }

    private async Task<ProcessBankFundingResult> ApplyBankResultAsync(
        Guid applicationId,
        Guid applicantUserId,
        Guid approvalId,
        Guid contractId,
        BankLoanPlanVersionRow plan,
        CreditEligibilityAssessmentRow eligibility,
        IExternalBankApprovalAdapter bankAdapter,
        BankApprovalResponse response,
        bool requiresDestinationAwareFunding,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken,
        bool joinBoundDecisionTransaction=false)
    {
        if(joinBoundDecisionTransaction&&(!requiresDestinationAwareFunding||
           dbContext.Database.CurrentTransaction is null||bankAdapter.Provider!=EfBankManualReview.ProviderName))
            throw new InvalidOperationException("Only a bound signed manual decision may join its review transaction.");
        // For immediate bound decisions the enclosing review owns the commit
        // (including the immutable decision, audit, allocation and transition).
        await using var transaction = joinBoundDecisionTransaction?null:await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var application = await dbContext.CreditApplications
            .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {applicationId} AND \"ApplicantUserId\" = {applicantUserId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        var approval = await dbContext.BankApprovals
            .FromSqlInterpolated($"SELECT * FROM bank_approvals WHERE \"Id\" = {approvalId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        var contract = await dbContext.LeaseContracts
            .SingleAsync(x => x.Id == contractId, cancellationToken);

        if (application.Status != CreditApplicationStatus.BankApprovalPending)
        {
            if(transaction is not null)await transaction.RollbackAsync(cancellationToken);
            return new ProcessBankFundingResult(
                ProcessBankFundingOutcome.InvalidState,
                ToView(application, contract, null, null));
        }

        // A mapping change while a response is in flight cannot cross provider boundaries.
        if (bankSelection is not null &&
            (bankSelection.ForBank(plan.BankId).Provider==EfBankManualReview.ProviderName)!=(bankAdapter.Provider==EfBankManualReview.ProviderName))
            return new ProcessBankFundingResult(ProcessBankFundingOutcome.Conflict,ToView(application,contract,null,null));

        if (bankAdapter.Provider == EfBankManualReview.ProviderName)
        {
            // Revalidate the exact immutable decision under the application lock.
            // A revocation or changed consent cannot race a trusted manual result.
            if (manualReview is null || !manualReview.OperationalDecisionsReady())
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.InvalidState, ToView(application, contract, null, null));
            var current = await manualReview.CurrentResponseAsync(new BankApprovalRequest(
                approvalId, applicationId, applicantUserId, plan.PlanId, plan.Version, plan.BankId,
                eligibility.MaximumEligibleLoanRial!.Value), cancellationToken);
            if (response != current)
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.Conflict, ToView(application, contract, null, null));
            if (current.Status == BankApprovalDecisionStatus.Indeterminate)
            {
                // A manual queue waiting for human review is not a provider error.
                // Keep BankApprovalPending and the durable approval row; no fake
                // financial result, attempt, audit, transition or post is written.
                return new ProcessBankFundingResult(ProcessBankFundingOutcome.BankApprovalIndeterminate,
                    ToView(application, contract, null, null));
            }
        }

        if(plan.StructuredDetailsJson is not null&&response.Status==BankApprovalDecisionStatus.Approved&&
            (!requiresDestinationAwareFunding||bankAdapter.Provider!=EfBankManualReview.ProviderName||
             response.ApprovedLoanRial is not >0||!await StructuredPublicPlanPolicy.ValidApprovedAmountAsync(dbContext,plan,contract,eligibility,response.ApprovedLoanRial.Value,cancellationToken)))
            return new ProcessBankFundingResult(ProcessBankFundingOutcome.Conflict,ToView(application,contract,null,null));

        approval.Provider = string.IsNullOrWhiteSpace(response.Provider)
            ? bankAdapter.Provider
            : response.Provider.Trim();
        approval.Status = response.Status.ToString();
        approval.ApprovedLoanRial = response.ApprovedLoanRial;
        approval.ExternalReference = response.ExternalReference;
        approval.ReasonCode = response.ReasonCode;
        approval.AttemptCount += 1;
        approval.UpdatedAtUtc = occurredAtUtc;

        var normalizedBankReference = string.IsNullOrWhiteSpace(response.ExternalReference)
            ? null
            : response.ExternalReference.Trim();

        if (response.Status == BankApprovalDecisionStatus.Declined
            && normalizedBankReference is not null)
        {
            approval.ExternalReference = normalizedBankReference;
            ApplyTransition(
                application,
                CreditApplicationStatus.Rejected,
                $"bank:{plan.BankId}",
                "The selected bank declined the credit application.",
                occurredAtUtc);

            AddAudit(applicationId, $"bank:{plan.BankId}", "bank_approval_declined", "The selected bank declined the credit application.", occurredAtUtc);
            AddOutbox("credit-application.bank-declined.v1", occurredAtUtc, new
            {
                applicationId,
                approvalId,
                bankId = plan.BankId,
                externalReference = approval.ExternalReference,
                occurredAtUtc,
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            if(transaction is not null)await transaction.CommitAsync(cancellationToken);
            return new ProcessBankFundingResult(
                ProcessBankFundingOutcome.BankDeclined,
                ToView(application, contract, null, null));
        }

        var approvedLoanRial = response.ApprovedLoanRial;
        if (response.Status != BankApprovalDecisionStatus.Approved
            || normalizedBankReference is null
            || approvedLoanRial is null
            || approvedLoanRial <= 0m
            || approvedLoanRial != decimal.Truncate(approvedLoanRial.Value)
            || approvedLoanRial > eligibility.MaximumEligibleLoanRial
            || approvedLoanRial > eligibility.FullDepositEquivalentRial)
        {
            approval.Status = BankApprovalDecisionStatus.Indeterminate.ToString();
            approval.ApprovedLoanRial = null;
            approval.ReasonCode ??= response.Status == BankApprovalDecisionStatus.Approved
                ? "bank_approved_amount_invalid"
                : "bank_approval_indeterminate";

            MarkExternalIndeterminate(
                application,
                $"bank:{plan.BankId}",
                "Bank approval could not be reconciled to a valid approved loan amount.",
                occurredAtUtc);

            await dbContext.SaveChangesAsync(cancellationToken);
            if(transaction is not null)await transaction.CommitAsync(cancellationToken);
            return new ProcessBankFundingResult(
                ProcessBankFundingOutcome.BankApprovalIndeterminate,
                ToView(application, contract, null, null));
        }

        approval.ExternalReference = normalizedBankReference;

        var tenantContributionRial = CreditAllocationCalculator.CalculateTenantContribution(
            eligibility.FullDepositEquivalentRial,
            approvedLoanRial.Value);

        var allocation = new FundingAllocationRow
        {
            Id = Guid.NewGuid(),
            CreditApplicationId = applicationId,
            ContractId = contractId,
            BankLoanPlanId = plan.PlanId,
            BankLoanPlanVersion = plan.Version,
            BankId = plan.BankId,
            FullDepositEquivalentRial = eligibility.FullDepositEquivalentRial,
            MaximumEligibleLoanRial = eligibility.MaximumEligibleLoanRial!.Value,
            BankApprovedLoanRial = approvedLoanRial.Value,
            TenantContributionRial = tenantContributionRial,
            CreatedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc,
        };
        dbContext.FundingAllocations.Add(allocation);

        contract.BankLoanPlanId = plan.PlanId;
        contract.BankLoanPlanVersion = plan.Version;
        contract.UpdatedAtUtc = occurredAtUtc;

        ApplyTransition(
            application,
            CreditApplicationStatus.FundingPending,
            $"bank:{plan.BankId}",
            "The bank-approved loan amount was recorded and funding allocation was calculated.",
            occurredAtUtc);

        AddAudit(
            applicationId,
            $"bank:{plan.BankId}",
            "bank_approval_applied",
            "Funding allocation uses the bank-approved amount, not the theoretical eligibility ceiling.",
            occurredAtUtc);
        AddOutbox("credit-application.bank-approved.v1", occurredAtUtc, new
        {
            applicationId,
            approvalId,
            fundingAllocationId = allocation.Id,
            bankId = plan.BankId,
            fullDepositEquivalentRial = allocation.FullDepositEquivalentRial,
            maximumEligibleLoanRial = allocation.MaximumEligibleLoanRial,
            bankApprovedLoanRial = allocation.BankApprovedLoanRial,
            tenantContributionRial = allocation.TenantContributionRial,
            occurredAtUtc,
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        if(transaction is not null)await transaction.CommitAsync(cancellationToken);

        return new ProcessBankFundingResult(
            requiresDestinationAwareFunding
                ? ProcessBankFundingOutcome.AwaitingDestinationAwareFunding : ProcessBankFundingOutcome.Funded,
            ToView(application, contract, allocation, null));
    }

    private async Task<ProcessBankFundingResult> FreezePrincipalAsync(
        Guid applicationId,
        Guid applicantUserId,
        Guid contractId,
        FundingAllocationRow allocation,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        FundPrincipalFreezeRow request;

        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var application = await dbContext.CreditApplications
                .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {applicationId} AND \"ApplicantUserId\" = {applicantUserId} FOR UPDATE")
                .SingleAsync(cancellationToken);
            var contract = await dbContext.LeaseContracts
                .SingleAsync(x => x.Id == contractId, cancellationToken);
            var initialPrincipal = await dbContext.FrozenPrincipals
                .SingleOrDefaultAsync(x => x.ContractId == contractId, cancellationToken);

            if (application.Status == CreditApplicationStatus.ApprovedFunded && initialPrincipal is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.AlreadyFunded,
                    ToView(application, contract, allocation, initialPrincipal));
            }

            if (application.Status != CreditApplicationStatus.FundingPending)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new ProcessBankFundingResult(
                    ProcessBankFundingOutcome.InvalidState,
                    ToView(application, contract, allocation, initialPrincipal));
            }

            request = await dbContext.FundPrincipalFreezes
                .SingleOrDefaultAsync(x => x.FundingAllocationId == allocation.Id, cancellationToken)
                ?? new FundPrincipalFreezeRow
                {
                    Id = Guid.NewGuid(),
                    FundingAllocationId = allocation.Id,
                    Provider = fundAdapter.Provider,
                    Status = FundPrincipalFreezeStatus.Indeterminate.ToString(),
                    IdempotencyKey = $"fund-principal-freeze:{allocation.Id:D}:v1",
                    CreatedAtUtc = occurredAtUtc,
                    UpdatedAtUtc = occurredAtUtc,
                };

            if (dbContext.Entry(request).State == EntityState.Detached)
            {
                dbContext.FundPrincipalFreezes.Add(request);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var response = await fundAdapter.FreezePrincipalAsync(
            new FundPrincipalFreezeRequest(
                request.Id,
                allocation.Id,
                applicationId,
                contractId,
                allocation.BankId,
                allocation.BankApprovedLoanRial),
            cancellationToken);

        await using var resultTransaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var lockedApplication = await dbContext.CreditApplications
            .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {applicationId} AND \"ApplicantUserId\" = {applicantUserId} FOR UPDATE")
            .SingleAsync(cancellationToken);
        var lockedContract = await dbContext.LeaseContracts
            .SingleAsync(x => x.Id == contractId, cancellationToken);
        var lockedRequest = await dbContext.FundPrincipalFreezes
            .FromSqlInterpolated($"SELECT * FROM fund_principal_freezes WHERE \"Id\" = {request.Id} FOR UPDATE")
            .SingleAsync(cancellationToken);
        var existingPrincipal = await dbContext.FrozenPrincipals
            .SingleOrDefaultAsync(x => x.ContractId == contractId, cancellationToken);

        if (lockedApplication.Status != CreditApplicationStatus.FundingPending)
        {
            await resultTransaction.RollbackAsync(cancellationToken);
            return new ProcessBankFundingResult(
                ProcessBankFundingOutcome.InvalidState,
                ToView(lockedApplication, lockedContract, allocation, existingPrincipal));
        }

        lockedRequest.Provider = string.IsNullOrWhiteSpace(response.Provider)
            ? fundAdapter.Provider
            : response.Provider.Trim();
        lockedRequest.Status = response.Status.ToString();
        lockedRequest.FundReference = response.FundReference;
        lockedRequest.ExternalReference = response.ExternalReference;
        lockedRequest.ReasonCode = response.ReasonCode;
        lockedRequest.AttemptCount += 1;
        lockedRequest.UpdatedAtUtc = occurredAtUtc;

        if (response.Status != FundPrincipalFreezeStatus.Confirmed
            || string.IsNullOrWhiteSpace(response.FundReference)
            || string.IsNullOrWhiteSpace(response.ExternalReference))
        {
            lockedRequest.Status = FundPrincipalFreezeStatus.Indeterminate.ToString();
            lockedRequest.FundReference = null;
            lockedRequest.ReasonCode ??= "fund_principal_freeze_indeterminate";

            MarkExternalIndeterminate(
                lockedApplication,
                $"fund:{lockedRequest.Provider}",
                "The fund could not confirm that the bank principal is frozen.",
                occurredAtUtc);

            await dbContext.SaveChangesAsync(cancellationToken);
            await resultTransaction.CommitAsync(cancellationToken);
            return new ProcessBankFundingResult(
                ProcessBankFundingOutcome.FundingIndeterminate,
                ToView(lockedApplication, lockedContract, allocation, null));
        }

        var normalizedFundReference = response.FundReference.Trim();
        if (existingPrincipal is not null
            && (existingPrincipal.BankId != allocation.BankId
                || existingPrincipal.AmountRial != allocation.BankApprovedLoanRial
                || existingPrincipal.FundReference != normalizedFundReference))
        {
            await resultTransaction.RollbackAsync(cancellationToken);
            return new ProcessBankFundingResult(
                ProcessBankFundingOutcome.InvalidState,
                ToView(lockedApplication, lockedContract, allocation, existingPrincipal));
        }

        var frozenPrincipal = existingPrincipal ?? new FrozenPrincipalRow
        {
            ContractId = contractId,
            BankId = allocation.BankId,
            AmountRial = allocation.BankApprovedLoanRial,
            FundReference = normalizedFundReference,
            FrozenAtUtc = occurredAtUtc,
        };

        if (existingPrincipal is null)
        {
            dbContext.FrozenPrincipals.Add(frozenPrincipal);
        }

        ApplyTransition(
            lockedApplication,
            CreditApplicationStatus.ApprovedFunded,
            $"fund:{lockedRequest.Provider}",
            "The fund confirmed receipt and freeze of the bank principal.",
            occurredAtUtc);

        AddAudit(
            applicationId,
            $"fund:{lockedRequest.Provider}",
            "bank_principal_frozen",
            "Bank principal is recorded as a separate frozen resource and is not available for coverage spending.",
            occurredAtUtc);
        AddOutbox("credit-application.funding-completed.v1", occurredAtUtc, new
        {
            applicationId,
            fundingAllocationId = allocation.Id,
            contractId,
            bankId = allocation.BankId,
            bankApprovedLoanRial = allocation.BankApprovedLoanRial,
            tenantContributionRial = allocation.TenantContributionRial,
            fundReference = normalizedFundReference,
            occurredAtUtc,
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        await resultTransaction.CommitAsync(cancellationToken);

        return new ProcessBankFundingResult(
            ProcessBankFundingOutcome.Funded,
            ToView(lockedApplication, lockedContract, allocation, frozenPrincipal));
    }

    private async Task<bool> MatchesTrustedContractSnapshotAsync(
        Guid contractId,
        CreditEligibilityAssessmentRow eligibility,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(eligibility.ExternalSubGrade)
            || eligibility.MaximumEligibleLoanRial is null)
        {
            return false;
        }

        var contract=await dbContext.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(c=>c.Id==contractId,cancellationToken);
        if(contract is null)return false;
        var plan=await dbContext.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(p=>p.PlanId==contract.BankLoanPlanId&&p.Version==contract.BankLoanPlanVersion,cancellationToken);
        if(plan is null)return false;
        if(plan.StructuredDetailsJson is not null)
        {
            if(!StructuredPublicPlanPolicy.UnderwritingEnabled(configuration,plan))return false;
            var trusted=await StructuredPublicPlanPolicy.ReadTrustedTermsAsync(dbContext,plan,contract,cancellationToken);
            return trusted is not null&&StructuredPublicPlanPolicy.MatchesEligibility(trusted,eligibility);
        }

        var terms = await dbContext.LeaseContractTerms
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractId == contractId, cancellationToken);

        if (terms is null
            || terms.Calendar != "Persian"
            || terms.TermMonths != BankLoanPlanVersion.RequiredTermMonths
            || terms.FullDepositEquivalentRial != eligibility.FullDepositEquivalentRial
            || terms.FullDepositEquivalentRial <= 0m
            || terms.FullDepositEquivalentRial != decimal.Truncate(terms.FullDepositEquivalentRial)
            || string.IsNullOrWhiteSpace(terms.SourceReference))
        {
            return false;
        }

        decimal calculatedFullDeposit;
        decimal calculatedMaximumLoan;
        try
        {
            calculatedFullDeposit = FullDepositCalculator.Calculate(
                terms.CashDepositRial,
                terms.MonthlyRentRial);
            calculatedMaximumLoan = CreditAllocationCalculator.CalculateMaximumLoan(
                terms.FullDepositEquivalentRial,
                eligibility.ExternalSubGrade);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (calculatedFullDeposit != terms.FullDepositEquivalentRial
            || calculatedMaximumLoan != eligibility.MaximumEligibleLoanRial.Value)
        {
            return false;
        }

        var schedule = await dbContext.LeaseContractScheduleMonths
            .AsNoTracking()
            .Where(x => x.ContractId == contractId)
            .OrderBy(x => x.ContractMonthNumber)
            .ToListAsync(cancellationToken);

        if (schedule.Count != BankLoanPlanVersion.RequiredTermMonths)
        {
            return false;
        }

        for (var index = 0; index < schedule.Count; index++)
        {
            var month = schedule[index];
            if (month.ContractMonthNumber != index + 1
                || month.OwnerPaymentRial < 0m
                || month.BankInterestRial < 0m
                || month.OwnerPaymentRial != decimal.Truncate(month.OwnerPaymentRial)
                || month.BankInterestRial != decimal.Truncate(month.BankInterestRial)
                || (month.OwnerPaymentRial == 0m && month.BankInterestRial == 0m)
                || (index > 0 && schedule[index - 1].DueAtUtc >= month.DueAtUtc))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AllocationMatchesTrustedState(
        FundingAllocationRow allocation,
        CreditApplicationRow application,
        LeaseContractRow contract,
        BankLoanPlanVersionRow plan,
        CreditEligibilityAssessmentRow eligibility)
    {
        if (eligibility.MaximumEligibleLoanRial is null)
        {
            return false;
        }

        if (allocation.CreditApplicationId != application.Id
            || allocation.ContractId != contract.Id
            || allocation.BankLoanPlanId != plan.PlanId
            || !string.Equals(allocation.BankLoanPlanVersion, plan.Version, StringComparison.Ordinal)
            || !string.Equals(allocation.BankId, plan.BankId, StringComparison.Ordinal)
            || allocation.FullDepositEquivalentRial != eligibility.FullDepositEquivalentRial
            || allocation.MaximumEligibleLoanRial != eligibility.MaximumEligibleLoanRial.Value
            || allocation.BankApprovedLoanRial <= 0m
            || allocation.BankApprovedLoanRial != decimal.Truncate(allocation.BankApprovedLoanRial)
            || allocation.BankApprovedLoanRial > eligibility.MaximumEligibleLoanRial.Value)
        {
            return false;
        }

        return allocation.TenantContributionRial
            == CreditAllocationCalculator.CalculateTenantContribution(
                eligibility.FullDepositEquivalentRial,
                allocation.BankApprovedLoanRial);
    }

    private void MarkExternalIndeterminate(
        CreditApplicationRow application,
        string actorId,
        string reason,
        DateTimeOffset occurredAtUtc)
    {
        ApplyTransition(
            application,
            CreditApplicationStatus.ExternalCheckIndeterminate,
            actorId,
            reason,
            occurredAtUtc);
        AddAudit(application.Id, actorId, "external_financial_result_indeterminate", reason, occurredAtUtc);
    }

    private void ApplyTransition(
        CreditApplicationRow application,
        CreditApplicationStatus next,
        string actorId,
        string reason,
        DateTimeOffset occurredAtUtc)
    {
        var workflow = CreditApplicationWorkflow.Restore(application.Status);
        var transition = workflow.MoveTo(next, actorId, reason, occurredAtUtc);
        application.Status = transition.To;
        application.UpdatedAtUtc = occurredAtUtc;

        dbContext.WorkflowTransitions.Add(new WorkflowTransitionRow
        {
            Id = Guid.NewGuid(),
            AggregateType = AggregateType,
            AggregateId = application.Id,
            FromStatus = transition.From.ToString(),
            ToStatus = transition.To.ToString(),
            ActorId = transition.ActorId,
            Reason = transition.Reason,
            OccurredAtUtc = transition.OccurredAtUtc,
        });
    }

    private void AddAudit(
        Guid applicationId,
        string actorId,
        string action,
        string reason,
        DateTimeOffset occurredAtUtc) =>
        dbContext.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(),
            AggregateType = AggregateType,
            AggregateId = applicationId,
            ActorId = actorId,
            Action = action,
            Reason = reason,
            OccurredAtUtc = occurredAtUtc,
        });

    private void AddOutbox(
        string type,
        DateTimeOffset occurredAtUtc,
        object payload) =>
        dbContext.OutboxMessages.Add(new OutboxMessageRow
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = occurredAtUtc,
            Type = type,
            PayloadJson = JsonSerializer.Serialize(payload),
        });

    private static bool IsProcessableState(CreditApplicationStatus status) =>
        status is CreditApplicationStatus.DecisionReady
            or CreditApplicationStatus.BankApprovalPending
            or CreditApplicationStatus.FundingPending
            or CreditApplicationStatus.ExternalCheckIndeterminate
            or CreditApplicationStatus.ApprovedFunded;

    private static bool IsUsableEligibility(CreditEligibilityAssessmentRow? eligibility) =>
        eligibility is not null
            && eligibility.Status == nameof(ExternalCreditResultStatus.Valid)
            && eligibility.MaximumEligibleLoanRial is > 0m
            && eligibility.FullDepositEquivalentRial > 0m;

    private static BankFundingView ToView(
        CreditApplicationRow application,
        LeaseContractRow? contract,
        FundingAllocationRow? allocation,
        FrozenPrincipalRow? principal) =>
        new(
            application.Id,
            application.Status,
            contract?.Id,
            allocation?.BankId,
            allocation?.FullDepositEquivalentRial,
            allocation?.MaximumEligibleLoanRial,
            allocation?.BankApprovedLoanRial,
            allocation?.TenantContributionRial,
            principal?.FundReference,
            application.UpdatedAtUtc);
}
