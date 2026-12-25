using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Charkhoone.Application.Contracts;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.CreditApplications;
using Microsoft.Extensions.Configuration;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Contracts;

public sealed class EfLeaseFundingLifecycleService(CharkhooneDbContext dbContext,IConfiguration? configuration=null)
    : ILeaseFundingLifecycleService
{
    private const string ActorId = "system:lease-funding-lifecycle";
    private const string TenantFundingOperationType = "tenant_contribution_funding";

    public async Task<AdvanceLeaseFundingLifecycleResult> AdvanceAsync(
        Guid contractId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (contractId == Guid.Empty)
        {
            throw new ArgumentException("Contract id is required.", nameof(contractId));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var contract = await dbContext.LeaseContracts
            .FromSqlInterpolated($"SELECT * FROM lease_contracts WHERE \"Id\" = {contractId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        if (contract is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AdvanceLeaseFundingLifecycleResult(
                AdvanceLeaseFundingLifecycleOutcome.NotFound,
                contractId,
                null,
                0);
        }

        var initialStatus = contract.Status;

        if (contract.Status is LeaseContractStatus.Active
            or LeaseContractStatus.SettlementPending
            or LeaseContractStatus.Settled
            or LeaseContractStatus.CancellationPending
            or LeaseContractStatus.Cancelled)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AdvanceLeaseFundingLifecycleResult(
                AdvanceLeaseFundingLifecycleOutcome.AlreadyActivated,
                contract.Id,
                contract.Status,
                0);
        }

        if (contract.Status is not (
            LeaseContractStatus.Draft
            or LeaseContractStatus.AwaitingFunding
            or LeaseContractStatus.AwaitingCompletion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Invalid(contract.Id, initialStatus);
        }

        if (contract.CreditApplicationId is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Invalid(contract.Id, initialStatus);
        }

        var application = await dbContext.CreditApplications
            .SingleOrDefaultAsync(x => x.Id == contract.CreditApplicationId.Value, cancellationToken);
        if (application is null || application.ApplicantUserId != contract.TenantUserId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Invalid(contract.Id, initialStatus);
        }

        var allocation = await dbContext.FundingAllocations
            .SingleOrDefaultAsync(
                x => x.ContractId == contract.Id
                    && x.CreditApplicationId == application.Id,
                cancellationToken);

        if (allocation is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return contract.Status == LeaseContractStatus.Draft
                ? new AdvanceLeaseFundingLifecycleResult(
                    AdvanceLeaseFundingLifecycleOutcome.NotReady,
                    contract.Id,
                    contract.Status,
                    0)
                : Invalid(contract.Id, initialStatus);
        }

        if (!HasValidAllocationBinding(contract, allocation))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Invalid(contract.Id, initialStatus);
        }

        var appliedTransitions = 0;

        if (contract.Status == LeaseContractStatus.Draft)
        {
            ApplyTransition(
                contract,
                LeaseContractStatus.AwaitingFunding,
                "A bank-approved funding allocation is persisted for this lease contract.",
                "contract_entered_awaiting_funding",
                "lease-contract.awaiting-funding.v1",
                occurredAtUtc,
                new
                {
                    contractId = contract.Id,
                    applicationId = application.Id,
                    fundingAllocationId = allocation.Id,
                    bankId = allocation.BankId,
                    bankApprovedLoanRial = allocation.BankApprovedLoanRial,
                    tenantContributionRial = allocation.TenantContributionRial,
                    occurredAtUtc,
                });
            appliedTransitions++;
        }

        if (contract.Status == LeaseContractStatus.AwaitingFunding)
        {
            if (application.Status != CreditApplicationStatus.ApprovedFunded)
            {
                await CommitAsync(cancellationToken);
                return AdvancedOrNotReady(contract, appliedTransitions);
            }

            var principal = await dbContext.FrozenPrincipals
                .SingleOrDefaultAsync(x => x.ContractId == contract.Id, cancellationToken);
            var freeze = await dbContext.FundPrincipalFreezes
                .SingleOrDefaultAsync(x => x.FundingAllocationId == allocation.Id, cancellationToken);

            if (principal is null || freeze is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Invalid(contract.Id, initialStatus);
            }

            if (!HasValidFrozenPrincipalEvidence(allocation, principal, freeze))
            {
                await transaction.RollbackAsync(cancellationToken);
                return Invalid(contract.Id, initialStatus);
            }

            ApplyTransition(
                contract,
                LeaseContractStatus.AwaitingCompletion,
                "The fund confirmed the exact frozen bank principal for the persisted funding allocation.",
                "contract_entered_awaiting_completion",
                "lease-contract.awaiting-completion.v1",
                occurredAtUtc,
                new
                {
                    contractId = contract.Id,
                    applicationId = application.Id,
                    fundingAllocationId = allocation.Id,
                    bankId = allocation.BankId,
                    bankApprovedLoanRial = allocation.BankApprovedLoanRial,
                    fundProvider = freeze.Provider.Trim(),
                    fundReference = freeze.FundReference!.Trim(),
                    occurredAtUtc,
                });
            appliedTransitions++;
        }

        if (contract.Status == LeaseContractStatus.AwaitingCompletion)
        {
            var tenantReady = allocation.TenantContributionRial == 0m
                ? await ValidateZeroContributionStateAsync(allocation, contract.Id, cancellationToken)
                : await ValidatePositiveContributionStateAsync(allocation, contract.Id, cancellationToken);

            if (tenantReady == FundingReadiness.Invalid)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Invalid(contract.Id, initialStatus);
            }

            if (tenantReady == FundingReadiness.NotReady)
            {
                await CommitAsync(cancellationToken);
                return AdvancedOrNotReady(contract, appliedTransitions);
            }

            var termsReady = await ValidateContractTermsSnapshotAsync(
                allocation,
                contract.Id,
                cancellationToken);
            if (termsReady == FundingReadiness.Invalid)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Invalid(contract.Id, initialStatus);
            }

            if (termsReady == FundingReadiness.NotReady)
            {
                await CommitAsync(cancellationToken);
                return AdvancedOrNotReady(contract, appliedTransitions);
            }

            if((configuration?.GetValue<bool>("MembershipUsage:Enabled")==true || await CustomerIntakeSummary.ReadAsync(dbContext,allocation.CreditApplicationId,cancellationToken) is not null) &&
                !await EfMembershipUsageService.HasValidBindingAsync(dbContext,allocation,contract.TenantUserId,cancellationToken))
            {
                await CommitAsync(cancellationToken);
                return AdvancedOrNotReady(contract,appliedTransitions);
            }

            if (configuration?.GetValue<bool>("ContractFinalConfirmation:Enabled") == true || await CustomerIntakeSummary.ReadAsync(dbContext,allocation.CreditApplicationId,cancellationToken) is not null)
            {
                var finalTerms = await BuildConfirmationTermsAsync(contract, allocation, cancellationToken);
                if (finalTerms is null || contract.TenantUserId == contract.OwnerUserId ||
                    !await HasPartyConfirmationAsync(contract, contract.TenantUserId, finalTerms.Revision, cancellationToken) ||
                    !await HasPartyConfirmationAsync(contract, contract.OwnerUserId, finalTerms.Revision, cancellationToken))
                {
                    await CommitAsync(cancellationToken);
                    return AdvancedOrNotReady(contract, appliedTransitions);
                }
            }

            ApplyTransition(
                contract,
                LeaseContractStatus.Active,
                allocation.TenantContributionRial == 0m
                    ? "Bank principal funding is complete and this allocation requires no tenant contribution."
                    : "Bank principal funding and the exact tenant contribution are both confirmed and posted.",
                "contract_activated",
                "lease-contract.activated.v1",
                occurredAtUtc,
                new
                {
                    contractId = contract.Id,
                    applicationId = application.Id,
                    fundingAllocationId = allocation.Id,
                    tenantUserId = contract.TenantUserId,
                    ownerUserId = contract.OwnerUserId,
                    propertyId = contract.PropertyId,
                    bankId = allocation.BankId,
                    bankApprovedLoanRial = allocation.BankApprovedLoanRial,
                    tenantContributionRial = allocation.TenantContributionRial,
                    tenantContributionRequired = allocation.TenantContributionRial > 0m,
                    occurredAtUtc,
                });
            appliedTransitions++;
        }

        await CommitAsync(cancellationToken);

        return new AdvanceLeaseFundingLifecycleResult(
            contract.Status == LeaseContractStatus.Active
                ? AdvanceLeaseFundingLifecycleOutcome.Activated
                : AdvanceLeaseFundingLifecycleOutcome.Advanced,
            contract.Id,
            contract.Status,
            appliedTransitions);

        async Task CommitAsync(CancellationToken token)
        {
            await dbContext.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
    }


    private const string ConfirmationAction = "contract_party_final_confirmation_v1";
    private bool ConfirmationEnabled => configuration?.GetValue<bool>("ContractFinalConfirmation:Enabled") == true;

    public async Task<FinalConfirmationView?> ReadFinalConfirmationAsync(Guid contractId, Guid userId, CancellationToken ct = default)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var contract = await dbContext.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == contractId && (x.TenantUserId == userId || x.OwnerUserId == userId), ct);
        if (contract is null || contract.TenantUserId == contract.OwnerUserId) return null;
        var view = await BuildConfirmationViewAsync(contract, userId, ct);
        await tx.CommitAsync(ct);
        return view;
    }

    public async Task<string> ConfirmFinalTermsAsync(Guid contractId, Guid userId, string revision, DateTimeOffset now, CancellationToken ct = default)
    {
        if (!ConfirmationEnabled) return "Disabled";
        await using var tx = await dbContext.Database.BeginTransactionAsync(ct);
        // Only serialize consent writes; activation remains in the financial worker.
        // The worker cannot activate until both immutable audit receipts are committed.
        var key = BitConverter.ToInt64(contractId.ToByteArray(), 0) ^ 0x43484B46494E414CL;
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", ct);
        var contract = await dbContext.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == contractId && (x.TenantUserId == userId || x.OwnerUserId == userId), ct);
        if (contract is null || contract.TenantUserId == contract.OwnerUserId) return "NotFound";
        var view = await BuildConfirmationViewAsync(contract, userId, ct);
        if (view.Revision is null || view.Revision != revision) return "Stale";
        if (view.SelfConfirmed) return "AlreadyConfirmed";
        if (!view.CanConfirm) return "NotReady";

        dbContext.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "LeaseContract", AggregateId = contract.Id,
            ActorId = userId.ToString("D"), Action = ConfirmationAction,
            Reason = $"terms-sha256:{revision}", OccurredAtUtc = now,
        });
        await dbContext.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return "Confirmed";
    }

    private async Task<FinalConfirmationView> BuildConfirmationViewAsync(LeaseContractRow contract, Guid userId, CancellationToken ct)
    {
        var tenant = contract.TenantUserId == userId;
        var otherId = tenant ? contract.OwnerUserId : contract.TenantUserId;
        var allocation = await dbContext.FundingAllocations.AsNoTracking().SingleOrDefaultAsync(
            x => x.ContractId == contract.Id && x.CreditApplicationId == contract.CreditApplicationId, ct);
        var terms = allocation is null ? null : await BuildConfirmationTermsAsync(contract, allocation, ct);
        var self = terms is not null && await HasPartyConfirmationAsync(contract, userId, terms.Revision, ct);
        var other = terms is not null && await HasPartyConfirmationAsync(contract, otherId, terms.Revision, ct);
        var ready = ConfirmationEnabled && !self && terms is not null && allocation is not null &&
            contract.Status == LeaseContractStatus.AwaitingCompletion &&
            await ReadyForFinalConfirmationAsync(contract, allocation, ct);
        return new FinalConfirmationView(contract.Id, tenant ? "Tenant" : "Owner", contract.Status.ToString(),
            ConfirmationEnabled, ready, self, other, terms?.Revision,
            terms is null ? null : new FinalConfirmationTerms(terms.Terms.PersianStartYear, terms.Terms.PersianStartMonth,
                terms.Terms.PersianStartDay, terms.Terms.TermMonths, Money(terms.Terms.CashDepositRial),
                Money(terms.Terms.MonthlyRentRial), Money(terms.Terms.FullDepositEquivalentRial),
                tenant ? Money(allocation!.BankApprovedLoanRial) : null,
                tenant ? Money(allocation!.TenantContributionRial) : null,
                terms.Schedule.Select(x => new FinalConfirmationMonth(x.ContractMonthNumber, x.DueAtUtc,
                    Money(tenant ? x.BankInterestRial : x.OwnerPaymentRial))).ToArray()));
    }

    private async Task<bool> ReadyForFinalConfirmationAsync(LeaseContractRow contract, FundingAllocationRow allocation, CancellationToken ct)
    {
        var application = await dbContext.CreditApplications.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == contract.CreditApplicationId && x.ApplicantUserId == contract.TenantUserId, ct);
        if (application?.Status != CreditApplicationStatus.ApprovedFunded) return false;
        var principal = await dbContext.FrozenPrincipals.AsNoTracking().SingleOrDefaultAsync(x => x.ContractId == contract.Id, ct);
        var freeze = await dbContext.FundPrincipalFreezes.AsNoTracking().SingleOrDefaultAsync(x => x.FundingAllocationId == allocation.Id, ct);
        if (principal is null || freeze is null || !HasValidFrozenPrincipalEvidence(allocation, principal, freeze)) return false;
        var contribution = allocation.TenantContributionRial == 0m
            ? await ValidateZeroContributionStateAsync(allocation, contract.Id, ct)
            : await ValidatePositiveContributionStateAsync(allocation, contract.Id, ct);
        if (contribution != FundingReadiness.Ready) return false;
        return (configuration?.GetValue<bool>("MembershipUsage:Enabled") != true && await CustomerIntakeSummary.ReadAsync(dbContext,allocation.CreditApplicationId,ct) is null) ||
            await EfMembershipUsageService.HasValidBindingAsync(dbContext, allocation, contract.TenantUserId, ct);
    }

    private async Task<ConfirmationTermsBinding?> BuildConfirmationTermsAsync(LeaseContractRow contract, FundingAllocationRow allocation, CancellationToken ct)
    {
        if (!HasValidAllocationBinding(contract, allocation) ||
            await ValidateContractTermsSnapshotAsync(allocation, contract.Id, ct) != FundingReadiness.Ready) return null;
        var terms = await dbContext.LeaseContractTerms.AsNoTracking().SingleAsync(x => x.ContractId == contract.Id, ct);
        var schedule = await dbContext.LeaseContractScheduleMonths.AsNoTracking().Where(x => x.ContractId == contract.Id)
            .OrderBy(x => x.ContractMonthNumber).ToListAsync(ct);
        // Bind consent to exact parties, bank plan, immutable terms, and schedule.
        // Never expose the private source/beneficiary identifiers in the response.
        var canonical = JsonSerializer.Serialize(new
        {
            ContractId = contract.Id, contract.TenantUserId, contract.OwnerUserId, contract.PropertyId, contract.CreditApplicationId,
            AllocationId = allocation.Id, allocation.BankLoanPlanId, allocation.BankLoanPlanVersion, allocation.BankId,
            allocation.BankApprovedLoanRial, allocation.TenantContributionRial,
            terms.Calendar, terms.PersianStartYear, terms.PersianStartMonth, terms.PersianStartDay, terms.TermMonths,
            terms.CashDepositRial, terms.MonthlyRentRial, terms.FullDepositEquivalentRial, terms.SourceReference,
            terms.OwnerBeneficiaryId, terms.BankBeneficiaryId,
            Schedule = schedule.Select(x => new { x.ContractMonthNumber, x.DueAtUtc, x.OwnerPaymentRial, x.BankInterestRial })
        });
        var revision = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        return new ConfirmationTermsBinding(revision, terms, schedule);
    }

    private Task<bool> HasPartyConfirmationAsync(LeaseContractRow contract, Guid userId, string revision, CancellationToken ct) =>
        dbContext.AuditEvents.AsNoTracking().AnyAsync(x => x.AggregateType == "LeaseContract" && x.AggregateId == contract.Id &&
            x.ActorId == userId.ToString("D") && x.Action == ConfirmationAction && x.Reason == $"terms-sha256:{revision}", ct);

    private static string Money(decimal amount) => amount.ToString("0.############################", CultureInfo.InvariantCulture);
    private sealed record ConfirmationTermsBinding(string Revision, LeaseContractTermsRow Terms, IReadOnlyList<LeaseContractScheduleMonthRow> Schedule);

    private async Task<FundingReadiness> ValidateContractTermsSnapshotAsync(
        FundingAllocationRow allocation,
        Guid contractId,
        CancellationToken cancellationToken)
    {
        var terms = await dbContext.LeaseContractTerms
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractId == contractId, cancellationToken);
        if (terms is null)
        {
            return FundingReadiness.NotReady;
        }

        var schedule = await dbContext.LeaseContractScheduleMonths
            .AsNoTracking()
            .Where(x => x.ContractId == contractId)
            .OrderBy(x => x.ContractMonthNumber)
            .ToListAsync(cancellationToken);

        if (terms.Calendar != "Persian"
            || terms.TermMonths != 12
            || terms.FullDepositEquivalentRial != allocation.FullDepositEquivalentRial
            || terms.CashDepositRial < 0m
            || terms.MonthlyRentRial < 0m
            || terms.CashDepositRial != decimal.Truncate(terms.CashDepositRial)
            || terms.MonthlyRentRial != decimal.Truncate(terms.MonthlyRentRial)
            || terms.FullDepositEquivalentRial != decimal.Truncate(terms.FullDepositEquivalentRial)
            || string.IsNullOrWhiteSpace(terms.OwnerBeneficiaryId)
            || string.IsNullOrWhiteSpace(terms.BankBeneficiaryId)
            || string.IsNullOrWhiteSpace(terms.SourceReference)
            || schedule.Count != 12)
        {
            return FundingReadiness.Invalid;
        }

        var expectedFullDeposit = FullDepositCalculator.Calculate(
            terms.CashDepositRial,
            terms.MonthlyRentRial);
        if (expectedFullDeposit != terms.FullDepositEquivalentRial)
        {
            return FundingReadiness.Invalid;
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
                return FundingReadiness.Invalid;
            }
        }

        return FundingReadiness.Ready;
    }

    private async Task<FundingReadiness> ValidatePositiveContributionStateAsync(
        FundingAllocationRow allocation,
        Guid contractId,
        CancellationToken cancellationToken)
    {
        var contribution = await dbContext.TenantContributions
            .SingleOrDefaultAsync(x => x.ContractId == contractId, cancellationToken);
        var funding = await dbContext.TenantContributionFundings
            .SingleOrDefaultAsync(x => x.FundingAllocationId == allocation.Id, cancellationToken);

        if (contribution is null && funding is null)
        {
            return FundingReadiness.NotReady;
        }

        if (funding is null)
        {
            return FundingReadiness.Invalid;
        }

        var external = await dbContext.ExternalTransactions
            .SingleOrDefaultAsync(x => x.Id == funding.ExternalTransactionId, cancellationToken);
        if (external is null)
        {
            return FundingReadiness.Invalid;
        }

        var expectedExternalKey = $"tenant-contribution-funding:{allocation.Id:D}:v1";
        var externalMatches =
            external.AggregateType == "LeaseContract"
            && external.AggregateId == contractId
            && external.OperationType == TenantFundingOperationType
            && external.AmountRial == allocation.TenantContributionRial
            && external.Currency == "IRR"
            && external.IdempotencyKey == expectedExternalKey;

        if (!externalMatches)
        {
            return FundingReadiness.Invalid;
        }

        if (contribution is null)
        {
            return external.Status is ExternalTransactionStatus.Pending or ExternalTransactionStatus.Unknown
                ? FundingReadiness.NotReady
                : FundingReadiness.Invalid;
        }

        var journal = await dbContext.JournalEntries
            .SingleOrDefaultAsync(
                x => x.IdempotencyKey == $"journal:tenant-contribution-funding:{allocation.Id:D}:v1",
                cancellationToken);
        if (journal is null)
        {
            return FundingReadiness.Invalid;
        }

        var valid =
            contribution.FundingAllocationId == allocation.Id
            && contribution.InitialAmountRial == allocation.TenantContributionRial
            && !string.IsNullOrWhiteSpace(contribution.FundReference)
            && !string.IsNullOrWhiteSpace(funding.FundReference)
            && string.Equals(
                contribution.FundReference.Trim(),
                funding.FundReference.Trim(),
                StringComparison.Ordinal)
            && external.Status == ExternalTransactionStatus.Succeeded
            && journal.ReferenceType == "ExternalTransaction"
            && journal.ReferenceId == external.Id
            && journal.ReversalOfJournalEntryId is null
            && !await dbContext.JournalEntries.AsNoTracking().AnyAsync(x => x.ReversalOfJournalEntryId == journal.Id, cancellationToken);

        return valid ? FundingReadiness.Ready : FundingReadiness.Invalid;
    }

    private async Task<FundingReadiness> ValidateZeroContributionStateAsync(
        FundingAllocationRow allocation,
        Guid contractId,
        CancellationToken cancellationToken)
    {
        var hasContribution = await dbContext.TenantContributions
            .AnyAsync(x => x.ContractId == contractId, cancellationToken);
        var hasFunding = await dbContext.TenantContributionFundings
            .AnyAsync(x => x.FundingAllocationId == allocation.Id, cancellationToken);
        var hasExternal = await dbContext.ExternalTransactions
            .AnyAsync(
                x => x.IdempotencyKey == $"tenant-contribution-funding:{allocation.Id:D}:v1",
                cancellationToken);

        return hasContribution || hasFunding || hasExternal
            ? FundingReadiness.Invalid
            : FundingReadiness.Ready;
    }

    private void ApplyTransition(
        LeaseContractRow contract,
        LeaseContractStatus next,
        string reason,
        string auditAction,
        string outboxType,
        DateTimeOffset occurredAtUtc,
        object payload)
    {
        var workflow = LeaseContractWorkflow.Restore(contract.Status);
        var transition = workflow.MoveTo(next, ActorId, reason, occurredAtUtc);

        contract.Status = transition.To;
        contract.UpdatedAtUtc = occurredAtUtc;

        dbContext.WorkflowTransitions.Add(new WorkflowTransitionRow
        {
            Id = Guid.NewGuid(),
            AggregateType = "LeaseContract",
            AggregateId = contract.Id,
            FromStatus = transition.From.ToString(),
            ToStatus = transition.To.ToString(),
            ActorId = transition.ActorId,
            Reason = transition.Reason,
            OccurredAtUtc = transition.OccurredAtUtc,
        });

        dbContext.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(),
            AggregateType = "LeaseContract",
            AggregateId = contract.Id,
            ActorId = ActorId,
            Action = auditAction,
            Reason = reason,
            OccurredAtUtc = occurredAtUtc,
        });

        dbContext.OutboxMessages.Add(new OutboxMessageRow
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = occurredAtUtc,
            Type = outboxType,
            PayloadJson = JsonSerializer.Serialize(payload),
            AttemptCount = 0,
        });
    }

    private static bool HasValidAllocationBinding(
        LeaseContractRow contract,
        FundingAllocationRow allocation) =>
        allocation.BankApprovedLoanRial > 0m
        && allocation.TenantContributionRial >= 0m
        && allocation.FullDepositEquivalentRial
            == allocation.BankApprovedLoanRial + allocation.TenantContributionRial
        && contract.BankLoanPlanId == allocation.BankLoanPlanId
        && string.Equals(
            contract.BankLoanPlanVersion,
            allocation.BankLoanPlanVersion,
            StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(allocation.BankId);

    private static bool HasValidFrozenPrincipalEvidence(
        FundingAllocationRow allocation,
        FrozenPrincipalRow principal,
        FundPrincipalFreezeRow freeze) =>
        principal.BankId == allocation.BankId
        && principal.AmountRial == allocation.BankApprovedLoanRial
        && !string.IsNullOrWhiteSpace(principal.FundReference)
        && string.Equals(freeze.Status, "Confirmed", StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(freeze.Provider)
        && !string.IsNullOrWhiteSpace(freeze.FundReference)
        && string.Equals(
            principal.FundReference.Trim(),
            freeze.FundReference.Trim(),
            StringComparison.Ordinal);

    private static AdvanceLeaseFundingLifecycleResult AdvancedOrNotReady(
        LeaseContractRow contract,
        int appliedTransitions) =>
        new(
            appliedTransitions > 0
                ? AdvanceLeaseFundingLifecycleOutcome.Advanced
                : AdvanceLeaseFundingLifecycleOutcome.NotReady,
            contract.Id,
            contract.Status,
            appliedTransitions);

    private static AdvanceLeaseFundingLifecycleResult Invalid(
        Guid contractId,
        LeaseContractStatus persistedStatus) =>
        new(
            AdvanceLeaseFundingLifecycleOutcome.InvalidState,
            contractId,
            persistedStatus,
            0);

    private enum FundingReadiness
    {
        NotReady,
        Ready,
        Invalid,
    }
}

public sealed record FinalConfirmationMonth(int Month, DateTimeOffset DueAtUtc, string AmountRial);
public sealed record FinalConfirmationTerms(int PersianStartYear, int PersianStartMonth, int PersianStartDay, int TermMonths,
    string CashDepositRial, string MonthlyRentRial, string FullDepositEquivalentRial,
    string? BankApprovedLoanRial, string? TenantContributionRial, IReadOnlyList<FinalConfirmationMonth> Schedule);
public sealed record FinalConfirmationView(Guid ContractId, string Role, string ContractStatus,
    bool Enabled, bool CanConfirm, bool SelfConfirmed, bool OtherConfirmed, string? Revision, FinalConfirmationTerms? Terms);
