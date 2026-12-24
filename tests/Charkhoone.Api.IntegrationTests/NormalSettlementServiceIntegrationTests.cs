using Charkhoone.Application.Payments;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

/// <summary>
/// Real PostgreSQL settlement-service tests. Provider responses are deliberately
/// controlled test adapters, never claims about a live bank or fund.
/// </summary>
public sealed class NormalSettlementServiceIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    private readonly CharkhooneApiFactory _factory = factory;
    private const decimal BankPrincipalRial = 700_000_000m;
    private const decimal TenantContributionRial = 200_000_000m;

    public Task InitializeAsync() => _factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task UnknownBank_ThenExactBankAndMismatchedTenant_ThenExactTenant_CompletesOnce()
    {
        var now = DateTimeOffset.Parse("2026-09-18T18:00:00+00:00");
        var fixture = await SeedCandidateAsync(now);
        var bank = new RecordingBankReturnAdapter();
        var tenant = new RecordingTenantReturnAdapter();

        var first = await SettleAsync(fixture.ContractId, now, bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.Indeterminate, first.Outcome);
        Assert.NotNull(first.Settlement);
        Assert.Equal(NormalSettlementTransferStatus.Unknown, first.Settlement!.BankPrincipalStatus);
        Assert.Equal(NormalSettlementTransferStatus.Pending, first.Settlement.TenantResidualStatus);
        Assert.Equal(1, bank.CallCount);
        Assert.Equal(0, tenant.CallCount);

        await using (var db = CreateDbContext())
        {
            Assert.Equal(LeaseContractStatus.SettlementPending,
                (await db.LeaseContracts.AsNoTracking().SingleAsync(x => x.Id == fixture.ContractId)).Status);
            Assert.Equal(2, await db.ExternalTransactions.CountAsync(x =>
                x.AggregateId == fixture.ContractId &&
                (x.OperationType == "normal_settlement_bank_principal_return"
                 || x.OperationType == "normal_settlement_tenant_residual_return")));
            Assert.False(await db.JournalEntries.AnyAsync(x =>
                x.ReferenceType == "NormalSettlement" && x.ReferenceId == first.Settlement.Id));
            var initialCompletionPayloads = await db.OutboxMessages.AsNoTracking()
                .Where(x => x.Type == "lease-contract.normal-settlement-financially-completed.v1")
                .Select(x => x.PayloadJson)
                .ToListAsync();
            Assert.DoesNotContain(initialCompletionPayloads,
                payload => payload.Contains(
                    fixture.ContractId.ToString("D"), StringComparison.OrdinalIgnoreCase));
        }

        bank.Confirm = true;
        // A provider confirmation with an incorrect amount is not success.
        tenant.ConfirmMismatchedAmount = true;
        var second = await SettleAsync(fixture.ContractId, now.AddMinutes(1), bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.Indeterminate, second.Outcome);
        Assert.NotNull(second.Settlement);
        Assert.Equal(first.Settlement.Id, second.Settlement!.Id);
        Assert.Equal(NormalSettlementTransferStatus.Succeeded, second.Settlement.BankPrincipalStatus);
        Assert.Equal(NormalSettlementTransferStatus.Unknown, second.Settlement.TenantResidualStatus);
        Assert.Equal(2, bank.CallCount);
        Assert.Equal(1, tenant.CallCount);

        await using (var db = CreateDbContext())
        {
            var journals = await db.JournalEntries.AsNoTracking()
                .Where(x => x.ReferenceType == "NormalSettlement" && x.ReferenceId == second.Settlement.Id)
                .ToListAsync();
            Assert.Single(journals);
            Assert.Equal(second.Settlement.BankJournalEntryId, journals[0].Id);
            Assert.Null(second.Settlement.TenantJournalEntryId);
            var tenantExternal = await db.ExternalTransactions.AsNoTracking()
                .SingleAsync(x => x.Id == second.Settlement.TenantExternalTransactionId);
            Assert.Equal(ExternalTransactionStatus.Unknown, tenantExternal.Status);
            Assert.Equal("tenant_residual_return_confirmation_mismatch", tenantExternal.ReasonCode);
            Assert.Equal(LeaseContractStatus.SettlementPending,
                (await db.LeaseContracts.AsNoTracking().SingleAsync(x => x.Id == fixture.ContractId)).Status);
        }

        tenant.ConfirmMismatchedAmount = false;
        var third = await SettleAsync(fixture.ContractId, now.AddMinutes(2), bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.Completed, third.Outcome);
        Assert.NotNull(third.Settlement);
        Assert.Equal(NormalSettlementTransferStatus.Succeeded, third.Settlement!.BankPrincipalStatus);
        Assert.Equal(NormalSettlementTransferStatus.Succeeded, third.Settlement.TenantResidualStatus);
        Assert.Equal(BankPrincipalRial, third.Settlement.BankPrincipalAmountRial);
        Assert.Equal(TenantContributionRial, third.Settlement.TenantResidualAmountRial);
        Assert.Equal(now.AddMinutes(2), third.Settlement.CompletedAtUtc);
        Assert.Equal(2, bank.CallCount); // A confirmed bank return is not sent again.
        Assert.Equal(2, tenant.CallCount);
        Assert.Single(bank.Keys.Distinct());
        Assert.Single(tenant.Keys.Distinct());

        var replay = await SettleAsync(fixture.ContractId, now.AddMinutes(3), bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.AlreadyCompleted, replay.Outcome);
        Assert.Equal(third.Settlement.Id, replay.Settlement!.Id);
        Assert.Equal(2, bank.CallCount);
        Assert.Equal(2, tenant.CallCount);

        await using var verify = CreateDbContext();
        var contract = await verify.LeaseContracts.AsNoTracking()
            .SingleAsync(x => x.Id == fixture.ContractId);
        Assert.Equal(LeaseContractStatus.Settled, contract.Status);
        var frozen = await verify.FrozenPrincipals.AsNoTracking()
            .SingleAsync(x => x.ContractId == fixture.ContractId);
        Assert.Equal(BankPrincipalRial, frozen.AmountRial);
        Assert.Equal(fixture.FundReference, frozen.FundReference);
        Assert.Equal(2, await verify.ExternalTransactions.CountAsync(x =>
            x.AggregateId == fixture.ContractId
            && (x.OperationType == "normal_settlement_bank_principal_return"
                || x.OperationType == "normal_settlement_tenant_residual_return")
            && x.Status == ExternalTransactionStatus.Succeeded));
        var settlementJournals = await verify.JournalEntries.AsNoTracking()
            .Where(x => x.ReferenceType == "NormalSettlement" && x.ReferenceId == third.Settlement.Id)
            .ToListAsync();
        Assert.Equal(2, settlementJournals.Count);
        Assert.Contains(settlementJournals, x => x.Id == third.Settlement.BankJournalEntryId);
        Assert.Contains(settlementJournals, x => x.Id == third.Settlement.TenantJournalEntryId);
        foreach (var journal in settlementJournals)
        {
            var lines = await verify.JournalLines.AsNoTracking()
                .Where(x => x.JournalEntryId == journal.Id).ToListAsync();
            Assert.Equal(2, lines.Count);
            Assert.Equal(lines.Sum(x => x.DebitRial), lines.Sum(x => x.CreditRial));
        }
        Assert.Equal(1, await verify.WorkflowTransitions.CountAsync(x =>
            x.AggregateId == fixture.ContractId
            && x.FromStatus == LeaseContractStatus.SettlementPending.ToString()
            && x.ToStatus == LeaseContractStatus.Settled.ToString()));
        Assert.Equal(1, await verify.AuditEvents.CountAsync(x =>
            x.AggregateId == fixture.ContractId
            && x.Action == "normal_settlement_financially_completed"));
        var completionPayloads = await verify.OutboxMessages.AsNoTracking()
            .Where(x => x.Type == "lease-contract.normal-settlement-financially-completed.v1")
            .Select(x => x.PayloadJson).ToListAsync();
        Assert.Single(completionPayloads,
            payload => payload.Contains(fixture.ContractId.ToString("D"), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DefinitiveBankFailure_IsTerminal_NoSecondAdapterCallOrJournal()
    {
        var now = DateTimeOffset.Parse("2026-09-18T18:00:00+00:00");
        var fixture = await SeedCandidateAsync(now);
        var bank = new RecordingBankReturnAdapter { Fail = true };
        var tenant = new RecordingTenantReturnAdapter();

        var first = await SettleAsync(fixture.ContractId, now, bank, tenant);
        var replay = await SettleAsync(fixture.ContractId, now.AddMinutes(1), bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.Failed, first.Outcome);
        Assert.Equal(SettleNormalContractOutcome.Failed, replay.Outcome);
        Assert.Equal(1, bank.CallCount);
        Assert.Equal(0, tenant.CallCount);
        Assert.Equal(NormalSettlementTransferStatus.Failed, replay.Settlement!.BankPrincipalStatus);

        await using var db = CreateDbContext();
        Assert.Equal(LeaseContractStatus.SettlementPending,
            (await db.LeaseContracts.AsNoTracking().SingleAsync(x => x.Id == fixture.ContractId)).Status);
        Assert.False(await db.JournalEntries.AnyAsync(x =>
            x.ReferenceType == "NormalSettlement" && x.ReferenceId == replay.Settlement.Id));
        Assert.False(await db.AuditEvents.AnyAsync(x =>
            x.AggregateId == fixture.ContractId && x.Action == "contract_settled_after_normal_maturity"));
        Assert.Equal(1, await db.ExternalTransactions.CountAsync(x =>
            x.AggregateId == fixture.ContractId
            && x.OperationType == "normal_settlement_bank_principal_return"
            && x.Status == ExternalTransactionStatus.Failed));
    }

    [Fact]
    public async Task ConfirmedAmountWithoutBankReference_RemainsUnknownUntilExactReferencedReply()
    {
        var now = DateTimeOffset.Parse("2026-09-18T18:00:00+00:00");
        var fixture = await SeedCandidateAsync(now);
        var bank = new RecordingBankReturnAdapter
        {
            Confirm = true,
            OmitExternalReference = true,
        };
        var tenant = new RecordingTenantReturnAdapter();

        var unresolved = await SettleAsync(fixture.ContractId, now, bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.Indeterminate, unresolved.Outcome);
        Assert.NotNull(unresolved.Settlement);
        Assert.Equal(NormalSettlementTransferStatus.Unknown, unresolved.Settlement!.BankPrincipalStatus);
        Assert.Null(unresolved.Settlement.BankJournalEntryId);
        Assert.Equal(0, tenant.CallCount);

        await using (var db = CreateDbContext())
        {
            var external = await db.ExternalTransactions.AsNoTracking()
                .SingleAsync(x => x.Id == unresolved.Settlement.BankExternalTransactionId);
            Assert.Equal(ExternalTransactionStatus.Unknown, external.Status);
            Assert.Equal("bank_principal_return_confirmation_mismatch", external.ReasonCode);
            Assert.False(await db.JournalEntries.AnyAsync(x =>
                x.ReferenceType == "NormalSettlement" && x.ReferenceId == unresolved.Settlement.Id));
        }

        bank.OmitExternalReference = false;
        var completed = await SettleAsync(fixture.ContractId, now.AddMinutes(1), bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.Completed, completed.Outcome);
        Assert.NotNull(completed.Settlement);
        Assert.Equal(unresolved.Settlement.Id, completed.Settlement!.Id);
        Assert.Equal(2, bank.CallCount);
        Assert.Equal(1, tenant.CallCount);
        Assert.Single(bank.Keys.Distinct());

        var replay = await SettleAsync(fixture.ContractId, now.AddMinutes(2), bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.AlreadyCompleted, replay.Outcome);
        Assert.Equal(2, bank.CallCount);
        Assert.Equal(1, tenant.CallCount);

        await using var verify = CreateDbContext();
        Assert.Equal(LeaseContractStatus.Settled,
            (await verify.LeaseContracts.AsNoTracking()
                .SingleAsync(x => x.Id == fixture.ContractId)).Status);
        Assert.Equal(1, await verify.AuditEvents.CountAsync(x =>
            x.AggregateId == fixture.ContractId
            && x.Action == "normal_settlement_financially_completed"));
    }

    [Fact]
    public async Task OpenMonthlyObligation_FailsClosed_BeforeCreatingExternalTransferEvidence()
    {
        var now = DateTimeOffset.Parse("2026-09-18T18:00:00+00:00");
        var fixture = await SeedCandidateAsync(now, leaveFinalMonthOpen: true);
        var bank = new RecordingBankReturnAdapter { Confirm = true };
        var tenant = new RecordingTenantReturnAdapter();

        var result = await SettleAsync(fixture.ContractId, now, bank, tenant);
        Assert.Equal(SettleNormalContractOutcome.InvalidState, result.Outcome);
        Assert.Null(result.Settlement);
        Assert.Equal(0, bank.CallCount);
        Assert.Equal(0, tenant.CallCount);

        await using var db = CreateDbContext();
        Assert.False(await db.NormalSettlements.AnyAsync(x => x.ContractId == fixture.ContractId));
        Assert.False(await db.ExternalTransactions.AnyAsync(x =>
            x.AggregateId == fixture.ContractId &&
            (x.OperationType == "normal_settlement_bank_principal_return"
             || x.OperationType == "normal_settlement_tenant_residual_return")));
        Assert.Equal(LeaseContractStatus.SettlementPending,
            (await db.LeaseContracts.AsNoTracking().SingleAsync(x => x.Id == fixture.ContractId)).Status);
    }

    private async Task<SettleNormalContractResult> SettleAsync(
        Guid contractId,
        DateTimeOffset occurredAt,
        IExternalBankPrincipalReturnAdapter bank,
        IExternalTenantResidualReturnAdapter tenant)
    {
        await using var db = CreateDbContext();
        return await new EfNormalSettlementService(db, bank, tenant).SettleAsync(contractId, occurredAt);
    }

    private async Task<Candidate> SeedCandidateAsync(DateTimeOffset now, bool leaveFinalMonthOpen = false)
    {
        var contractId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var allocationId = Guid.NewGuid();
        var planId = Guid.NewGuid();
        var fundReference = $"settlement-fund:{contractId:D}";
        var contributionTransactionId = Guid.NewGuid();
        var contributionJournalId = Guid.NewGuid();
        var heldAssetId = Guid.NewGuid();
        var tenantBalanceId = Guid.NewGuid();

        await using var db = CreateDbContext();
        db.Users.AddRange(
            new UserRow
            {
                Id = tenantId,
                OidcSubject = $"normal-settlement-tenant-{tenantId:D}",
                CreatedAtUtc = now.AddMonths(-13),
            },
            new UserRow
            {
                Id = ownerId,
                OidcSubject = $"normal-settlement-owner-{ownerId:D}",
                CreatedAtUtc = now.AddMonths(-13),
            });
        db.CreditApplications.Add(new CreditApplicationRow
        {
            Id = applicationId,
            ApplicantUserId = tenantId,
            Status = CreditApplicationStatus.ApprovedFunded,
            BankLoanPlanId = planId,
            BankLoanPlanVersion = "normal-settlement-test-plan-v1",
            CreatedAtUtc = now.AddMonths(-13),
            UpdatedAtUtc = now.AddMonths(-1),
        });
        db.LeaseContracts.Add(new LeaseContractRow
        {
            Id = contractId,
            TenantUserId = tenantId,
            OwnerUserId = ownerId,
            PropertyId = Guid.NewGuid(),
            CreditApplicationId = applicationId,
            Status = LeaseContractStatus.SettlementPending,
            BankLoanPlanId = planId,
            BankLoanPlanVersion = "normal-settlement-test-plan-v1",
            CreatedAtUtc = now.AddMonths(-13),
            UpdatedAtUtc = now,
        });
        db.FundingAllocations.Add(new FundingAllocationRow
        {
            Id = allocationId,
            CreditApplicationId = applicationId,
            ContractId = contractId,
            BankLoanPlanId = planId,
            BankLoanPlanVersion = "normal-settlement-test-plan-v1",
            BankId = "normal-settlement-test-bank",
            FullDepositEquivalentRial = BankPrincipalRial + TenantContributionRial,
            MaximumEligibleLoanRial = BankPrincipalRial + TenantContributionRial,
            BankApprovedLoanRial = BankPrincipalRial,
            TenantContributionRial = TenantContributionRial,
            CreatedAtUtc = now.AddMonths(-13),
            UpdatedAtUtc = now.AddMonths(-1),
        });
        db.FundPrincipalFreezes.Add(new FundPrincipalFreezeRow
        {
            Id = Guid.NewGuid(),
            FundingAllocationId = allocationId,
            Provider = "normal-settlement-test-fund",
            Status = "Confirmed",
            IdempotencyKey = $"test-freeze:{allocationId:D}",
            FundReference = fundReference,
            ExternalReference = $"test-fund-external:{allocationId:D}",
            AttemptCount = 1,
            CreatedAtUtc = now.AddMonths(-13),
            UpdatedAtUtc = now.AddMonths(-13),
        });
        db.FrozenPrincipals.Add(new FrozenPrincipalRow
        {
            ContractId = contractId,
            BankId = "normal-settlement-test-bank",
            AmountRial = BankPrincipalRial,
            FundReference = fundReference,
            FrozenAtUtc = now.AddMonths(-13),
        });
        db.TenantContributions.Add(new TenantContributionRow
        {
            ContractId = contractId,
            FundingAllocationId = allocationId,
            InitialAmountRial = TenantContributionRial,
            FundReference = $"tenant-contribution:{contractId:D}",
            FundedAtUtc = now.AddMonths(-13),
        });
        db.ExternalTransactions.Add(new ExternalTransactionRow
        {
            Id = contributionTransactionId,
            Provider = "test-tenant-funding",
            OperationType = "tenant_contribution_funding",
            AggregateType = "LeaseContract",
            AggregateId = contractId,
            Status = ExternalTransactionStatus.Succeeded,
            AmountRial = TenantContributionRial,
            Currency = "IRR",
            IdempotencyKey = $"test-tenant-funding:{allocationId:D}",
            ExternalReference = $"test-funding:{contributionTransactionId:D}",
            CreatedAtUtc = now.AddMonths(-13),
            UpdatedAtUtc = now.AddMonths(-13),
        });
        db.LedgerAccounts.AddRange(
            new LedgerAccountRow
            {
                Id = heldAssetId,
                Code = $"contract:{contractId:D}:fund-held-tenant-contribution",
                Name = "Fund-held tenant contribution",
                ContractId = contractId,
                Currency = "IRR",
                CreatedAtUtc = now.AddMonths(-13),
            },
            new LedgerAccountRow
            {
                Id = tenantBalanceId,
                Code = $"contract:{contractId:D}:tenant-contribution-balance",
                Name = "Tenant contribution balance",
                ContractId = contractId,
                Currency = "IRR",
                CreatedAtUtc = now.AddMonths(-13),
            });
        db.JournalEntries.Add(new JournalEntryRow
        {
            Id = contributionJournalId,
            ReferenceType = "ExternalTransaction",
            ReferenceId = contributionTransactionId,
            IdempotencyKey = $"test-tenant-contribution-journal:{allocationId:D}",
            Description = "Test-only confirmed tenant contribution",
            OccurredAtUtc = now.AddMonths(-13),
            PostedAtUtc = now.AddMonths(-13),
        });
        db.JournalLines.AddRange(
            new JournalLineRow
            {
                Id = Guid.NewGuid(),
                JournalEntryId = contributionJournalId,
                LedgerAccountId = heldAssetId,
                DebitRial = TenantContributionRial,
                CreditRial = 0m,
            },
            new JournalLineRow
            {
                Id = Guid.NewGuid(),
                JournalEntryId = contributionJournalId,
                LedgerAccountId = tenantBalanceId,
                DebitRial = 0m,
                CreditRial = TenantContributionRial,
            });
        for (var month = 1; month <= 12; month++)
        {
            var open = leaveFinalMonthOpen && month == 12;
            var dueAt = now.AddMonths(month - 13);
            db.MonthlyObligations.Add(new MonthlyObligationRow
            {
                Id = Guid.NewGuid(),
                ContractId = contractId,
                ContractMonthNumber = month,
                DueAtUtc = dueAt,
                Status = open ? MonthlyObligationStatus.Open : MonthlyObligationStatus.Paid,
                CreatedAtUtc = dueAt.AddDays(-2),
                UpdatedAtUtc = dueAt.AddHours(1),
                ClosedAtUtc = open ? null : dueAt.AddHours(1),
            });
        }

        await db.SaveChangesAsync();
        return new Candidate(contractId, fundReference);
    }

    private CharkhooneDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<CharkhooneDbContext>()
            .UseNpgsql(_factory.ConnectionString).Options;
        return new CharkhooneDbContext(options);
    }

    private sealed record Candidate(Guid ContractId, string FundReference);

    private sealed class RecordingBankReturnAdapter : IExternalBankPrincipalReturnAdapter
    {
        public string Provider => "normal-settlement-test-bank";
        public bool Confirm { get; set; }
        public bool Fail { get; set; }
        public bool OmitExternalReference { get; set; }
        public int CallCount { get; private set; }
        public List<string> Keys { get; } = [];

        public Task<ExternalBankPrincipalReturnResponse> EnsureOrQueryAsync(
            ExternalBankPrincipalReturnRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Keys.Add(request.IdempotencyKey);
            return Task.FromResult(Fail
                ? new ExternalBankPrincipalReturnResponse(
                    ExternalNormalSettlementTransferStatus.Failed, Provider, ReasonCode: "test-definitive-failure")
                : Confirm
                    ? new ExternalBankPrincipalReturnResponse(
                        ExternalNormalSettlementTransferStatus.Confirmed, Provider,
                        request.ExpectedAmountRial,
                        OmitExternalReference ? null : $"test-bank:{request.ContractId:D}")
                    : new ExternalBankPrincipalReturnResponse(
                        ExternalNormalSettlementTransferStatus.Indeterminate, Provider,
                        ReasonCode: "test-unknown-result"));
        }
    }

    private sealed class RecordingTenantReturnAdapter : IExternalTenantResidualReturnAdapter
    {
        public string Provider => "normal-settlement-test-tenant";
        public bool ConfirmMismatchedAmount { get; set; }
        public int CallCount { get; private set; }
        public List<string> Keys { get; } = [];

        public Task<ExternalTenantResidualReturnResponse> EnsureOrQueryAsync(
            ExternalTenantResidualReturnRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Keys.Add(request.IdempotencyKey);
            return Task.FromResult(new ExternalTenantResidualReturnResponse(
                ExternalNormalSettlementTransferStatus.Confirmed,
                Provider,
                ConfirmMismatchedAmount ? request.ExpectedAmountRial + 1m : request.ExpectedAmountRial,
                $"test-tenant:{request.ContractId:D}"));
        }
    }
}
