using System.Net;
using System.Text.Json;
using Charkhoone.Application.BankFunding;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class MobileBootstrapIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    private readonly CharkhooneApiFactory _factory = factory;

    public Task InitializeAsync() => _factory.MigrateAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AuthenticatedMobileBootstrap_ReadsOnlyOwnedPostgresData_WithExactRialText()
    {
        var now = DateTimeOffset.Parse("2199-09-19T03:00:00+00:00");
        var tenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var otherOwnerId = Guid.NewGuid();
        var unrelatedTenantId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        var unrelatedApplicationId = Guid.NewGuid();
        var planId = Guid.NewGuid();
        var unrelatedPlanId = Guid.NewGuid();
        var planRowId = Guid.NewGuid();
        var unrelatedPlanRowId = Guid.NewGuid();
        var contractId = Guid.NewGuid();
        var unrelatedContractId = Guid.NewGuid();
        var otherOwnerContractId = Guid.NewGuid();
        var obligationId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var unrelatedObligationId = Guid.NewGuid();
        var unrelatedPaymentId = Guid.NewGuid();
        var fundingExternalId = Guid.NewGuid();
        var fundingJournalId = Guid.NewGuid();
        var reversalJournalId = Guid.NewGuid();
        var debitAccountId = Guid.NewGuid();
        var creditAccountId = Guid.NewGuid();
        var settlementId = Guid.NewGuid();
        var ownerExternalId = Guid.NewGuid();
        var ownerJournalId = Guid.NewGuid();
        var bankPaymentId = Guid.NewGuid();
        var reversedBankPaymentId = Guid.NewGuid();
        var tenantSubject = $"mobile-tenant-{tenantId:D}";
        const decimal amountRial = 1234567890123456.78m;

        const decimal fullDepositEquivalentRial = 2234567890123456m;
        const decimal maximumEligibleLoanRial = 1234567890123456m;
        const decimal bankApprovedLoanRial = 1234567890123456m;
        const decimal tenantContributionRial = 1000000000000000m;

        await using (var seedScope = _factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            db.Users.AddRange(
                new UserRow
                {
                    Id = tenantId,
                    OidcSubject = tenantSubject,
                    CreatedAtUtc = now.AddDays(-3),
                },
                new UserRow
                {
                    Id = ownerId,
                    OidcSubject = $"mobile-owner-{ownerId:D}",
                    CreatedAtUtc = now.AddDays(-3),
                },
                new UserRow
                {
                    Id = otherOwnerId,
                    OidcSubject = $"mobile-other-owner-{otherOwnerId:D}",
                    CreatedAtUtc = now.AddDays(-3),
                },
                new UserRow
                {
                    Id = unrelatedTenantId,
                    OidcSubject = $"mobile-unrelated-{unrelatedTenantId:D}",
                    CreatedAtUtc = now.AddDays(-3),
                });

            db.BankLoanPlanVersions.AddRange(
                new BankLoanPlanVersionRow
                {
                    Id = planRowId,
                    PlanId = planId,
                    Version = "public-mobile-v1",
                    BankId = "mobile-bank",
                    Title = "Mobile authoritative plan",
                    InterestTerms = "persisted mobile terms",
                    Scope = BankLoanPlanScope.Public,
                    Status = BankLoanPlanStatus.Published,
                    TermMonths = BankLoanPlanVersion.RequiredTermMonths,
                    CreatedAtUtc = now.AddDays(-4),
                },
                new BankLoanPlanVersionRow
                {
                    Id = unrelatedPlanRowId,
                    PlanId = unrelatedPlanId,
                    Version = "unrelated-v1",
                    BankId = "unrelated-bank",
                    Title = "Unrelated financing plan",
                    InterestTerms = "must not leak",
                    Scope = BankLoanPlanScope.Public,
                    Status = BankLoanPlanStatus.Published,
                    TermMonths = BankLoanPlanVersion.RequiredTermMonths,
                    CreatedAtUtc = now.AddDays(-4),
                });

            db.CreditApplications.AddRange(
                new CreditApplicationRow
                {
                    Id = applicationId,
                    ApplicantUserId = tenantId,
                    Status = CreditApplicationStatus.ApprovedFunded,
                    BankLoanPlanId = planId,
                    BankLoanPlanVersion = "public-mobile-v1",
                    CreatedAtUtc = now.AddDays(-2),
                    UpdatedAtUtc = now.AddHours(-3),
                },
                new CreditApplicationRow
                {
                    Id = unrelatedApplicationId,
                    ApplicantUserId = unrelatedTenantId,
                    Status = CreditApplicationStatus.ApprovedFunded,
                    BankLoanPlanId = unrelatedPlanId,
                    BankLoanPlanVersion = "unrelated-v1",
                    CreatedAtUtc = now.AddDays(-2),
                    UpdatedAtUtc = now.AddHours(-1),
                });

            db.LeaseContracts.AddRange(
                new LeaseContractRow
                {
                    Id = contractId,
                    TenantUserId = tenantId,
                    OwnerUserId = ownerId,
                    PropertyId = Guid.NewGuid(),
                    CreditApplicationId = applicationId,
                    Status = LeaseContractStatus.Active,
                    BankLoanPlanId = planId,
                    BankLoanPlanVersion = "public-mobile-v1",
                    CreatedAtUtc = now.AddDays(-1),
                    UpdatedAtUtc = now.AddHours(-2),
                },
                new LeaseContractRow
                {
                    Id = unrelatedContractId,
                    TenantUserId = unrelatedTenantId,
                    OwnerUserId = ownerId,
                    PropertyId = Guid.NewGuid(),
                    CreditApplicationId = unrelatedApplicationId,
                    Status = LeaseContractStatus.Active,
                    BankLoanPlanId = unrelatedPlanId,
                    BankLoanPlanVersion = "unrelated-v1",
                    CreatedAtUtc = now.AddDays(-1),
                    UpdatedAtUtc = now.AddHours(-1),
                },
                new LeaseContractRow
                {
                    Id = otherOwnerContractId,
                    TenantUserId = unrelatedTenantId,
                    OwnerUserId = otherOwnerId,
                    PropertyId = Guid.NewGuid(),
                    CreditApplicationId = null,
                    Status = LeaseContractStatus.Draft,
                    CreatedAtUtc = now.AddDays(-1),
                    UpdatedAtUtc = now.AddHours(-1),
                });

            // Terms are an immutable, trusted Persian-calendar snapshot of
            // the funded lease. Its amount must match the funded allocation.
            db.LeaseContractTerms.Add(new LeaseContractTermsRow
            {
                ContractId = contractId,
                Calendar = "Persian",
                PersianStartYear = 1405,
                PersianStartMonth = 7,
                PersianStartDay = 15,
                TermMonths = 12,
                CashDepositRial = 2234564556790156m,
                MonthlyRentRial = 99999999m,
                FullDepositEquivalentRial = fullDepositEquivalentRial,
                OwnerBeneficiaryId = "owned-owner-beneficiary",
                BankBeneficiaryId = "owned-bank-beneficiary",
                SourceReference = "trusted-mobile-contract-source",
                CapturedAtUtc = now.AddHours(-2),
            });

            db.BankApprovals.AddRange(
                new BankApprovalRow
                {
                    Id = Guid.NewGuid(),
                    CreditApplicationId = applicationId,
                    Provider = "tenant-bank-provider",
                    Status = nameof(BankApprovalDecisionStatus.Approved),
                    MaximumEligibleLoanRial = maximumEligibleLoanRial,
                    ApprovedLoanRial = bankApprovedLoanRial,
                    IdempotencyKey = $"mobile-bank-approval:{applicationId:D}",
                    ExternalReference = "tenant-bank-reference",
                    ReasonCode = "approved_for_mobile_bootstrap",
                    AttemptCount = 1,
                    CreatedAtUtc = now.AddHours(-4),
                    UpdatedAtUtc = now.AddHours(-3),
                },
                new BankApprovalRow
                {
                    Id = Guid.NewGuid(),
                    CreditApplicationId = unrelatedApplicationId,
                    Provider = "unrelated-bank-provider",
                    Status = nameof(BankApprovalDecisionStatus.Approved),
                    MaximumEligibleLoanRial = 3_000_000_000m,
                    ApprovedLoanRial = 2_500_000_000m,
                    IdempotencyKey = $"mobile-bank-approval:{unrelatedApplicationId:D}",
                    ExternalReference = "unrelated-bank-reference",
                    ReasonCode = "must_not_leak",
                    AttemptCount = 1,
                    CreatedAtUtc = now.AddHours(-4),
                    UpdatedAtUtc = now.AddHours(-1),
                });

            db.FundingAllocations.AddRange(
                new FundingAllocationRow
                {
                    Id = Guid.NewGuid(),
                    CreditApplicationId = applicationId,
                    ContractId = contractId,
                    BankLoanPlanId = planId,
                    BankLoanPlanVersion = "public-mobile-v1",
                    BankId = "mobile-bank",
                    FullDepositEquivalentRial = fullDepositEquivalentRial,
                    MaximumEligibleLoanRial = maximumEligibleLoanRial,
                    BankApprovedLoanRial = bankApprovedLoanRial,
                    TenantContributionRial = tenantContributionRial,
                    CreatedAtUtc = now.AddHours(-3),
                    UpdatedAtUtc = now.AddHours(-3),
                },
                new FundingAllocationRow
                {
                    Id = Guid.NewGuid(),
                    CreditApplicationId = unrelatedApplicationId,
                    ContractId = unrelatedContractId,
                    BankLoanPlanId = unrelatedPlanId,
                    BankLoanPlanVersion = "unrelated-v1",
                    BankId = "unrelated-bank",
                    FullDepositEquivalentRial = 5_000_000_000m,
                    MaximumEligibleLoanRial = 3_000_000_000m,
                    BankApprovedLoanRial = 2_500_000_000m,
                    TenantContributionRial = 2_500_000_000m,
                    CreatedAtUtc = now.AddHours(-2),
                    UpdatedAtUtc = now.AddHours(-1),
                });

            db.MonthlyObligations.AddRange(
                new MonthlyObligationRow
                {
                    Id = obligationId,
                    ContractId = contractId,
                    ContractMonthNumber = 2,
                    DueAtUtc = now.AddDays(4),
                    Status = MonthlyObligationStatus.Open,
                    CreatedAtUtc = now.AddHours(-2),
                    UpdatedAtUtc = now.AddMinutes(-20),
                },
                new MonthlyObligationRow
                {
                    Id = unrelatedObligationId,
                    ContractId = unrelatedContractId,
                    ContractMonthNumber = 1,
                    DueAtUtc = now.AddDays(1),
                    Status = MonthlyObligationStatus.Open,
                    CreatedAtUtc = now.AddHours(-2),
                    UpdatedAtUtc = now.AddMinutes(-15),
                });

            db.PaymentInstructions.AddRange(
                new PaymentInstructionRow
                {
                    Id = paymentId,
                    ObligationId = obligationId,
                    DueAtUtc = now.AddDays(4),
                    BeneficiaryId = "mobile-owner-beneficiary",
                    AmountRial = amountRial,
                    IdempotencyKey = $"mobile-bootstrap-{paymentId:D}",
                    Status = PaymentInstructionStatus.Pending,
                    CreatedAtUtc = now.AddHours(-1),
                    UpdatedAtUtc = now.AddMinutes(-10),
                },
                new PaymentInstructionRow
                {
                    Id = unrelatedPaymentId,
                    ObligationId = unrelatedObligationId,
                    DueAtUtc = now.AddDays(1),
                    BeneficiaryId = "unrelated-beneficiary",
                    AmountRial = 999999999m,
                    IdempotencyKey = $"mobile-bootstrap-{unrelatedPaymentId:D}",
                    Status = PaymentInstructionStatus.Pending,
                    CreatedAtUtc = now.AddHours(-1),
                    UpdatedAtUtc = now.AddMinutes(-5),
                });

            // Terminal interest instructions are absent from mobile bootstrap,
            // but must be present in the subject-scoped financial history.
            db.PaymentInstructions.AddRange(
                new PaymentInstructionRow
                {
                    Id = bankPaymentId, ObligationId = obligationId, DueAtUtc = now.AddDays(4),
                    BeneficiaryId = "private-bank-beneficiary", AmountRial = amountRial,
                    IdempotencyKey = $"customer-history-{bankPaymentId:D}",
                    Status = PaymentInstructionStatus.Succeeded, CreatedAtUtc = now.AddHours(-1),
                    UpdatedAtUtc = now.AddMinutes(-3),
                },
                new PaymentInstructionRow
                {
                    Id = reversedBankPaymentId, ObligationId = unrelatedObligationId, DueAtUtc = now.AddDays(1),
                    BeneficiaryId = "unrelated-private-bank", AmountRial = 5000m,
                    IdempotencyKey = $"customer-history-{reversedBankPaymentId:D}",
                    Status = PaymentInstructionStatus.Reversed, CreatedAtUtc = now.AddHours(-1),
                    UpdatedAtUtc = now.AddMinutes(-2),
                });
            db.MonthlyObligationComponents.AddRange(
                new MonthlyObligationComponentRow
                {
                    PaymentInstructionId = bankPaymentId, MonthlyObligationId = obligationId,
                    Kind = MonthlyObligationComponentKind.BankInterest,
                },
                new MonthlyObligationComponentRow
                {
                    PaymentInstructionId = reversedBankPaymentId, MonthlyObligationId = unrelatedObligationId,
                    Kind = MonthlyObligationComponentKind.BankInterest,
                });

            db.MonthlyObligationComponents.AddRange(
                new MonthlyObligationComponentRow
                {
                    PaymentInstructionId = paymentId,
                    MonthlyObligationId = obligationId,
                    Kind = MonthlyObligationComponentKind.OwnerPayment,
                },
                new MonthlyObligationComponentRow
                {
                    PaymentInstructionId = unrelatedPaymentId,
                    MonthlyObligationId = unrelatedObligationId,
                    Kind = MonthlyObligationComponentKind.OwnerPayment,
                });

            // The payment instruction says Succeeded, but its external operation is indeterminate.
            // Customer status must still require reconciliation and never reveal provider details.
            db.ExternalTransactions.Add(new ExternalTransactionRow
            {
                Id = Guid.NewGuid(), Provider = "private-unknown-bank-provider",
                OperationType = "monthly_bank_interest_payment",
                AggregateType = "PaymentInstruction", AggregateId = bankPaymentId,
                AmountRial = amountRial, Currency = "IRR",
                Status = ExternalTransactionStatus.Unknown,
                IdempotencyKey = $"unknown-monthly-payment-{bankPaymentId:D}",
                CreatedAtUtc = now.AddHours(-1), UpdatedAtUtc = now.AddMinutes(-1)
            });
            await db.SaveChangesAsync();
        }

        try
        {
            using var client = _factory.CreateAuthenticatedClient(tenantSubject);
            var response = await client.GetAsync("/api/v1/mobile/bootstrap");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            Assert.Equal(tenantId, root.GetProperty("userId").GetGuid());

            var application = root.GetProperty("latestCreditApplication");
            Assert.Equal(applicationId, application.GetProperty("creditApplicationId").GetGuid());
            Assert.Equal(nameof(CreditApplicationStatus.ApprovedFunded), application.GetProperty("status").GetString());

            var plan = application.GetProperty("selectedPlan");
            Assert.Equal(planId, plan.GetProperty("planId").GetGuid());
            Assert.Equal("public-mobile-v1", plan.GetProperty("version").GetString());
            Assert.Equal("mobile-bank", plan.GetProperty("bankId").GetString());
            Assert.Equal("Mobile authoritative plan", plan.GetProperty("title").GetString());
            Assert.Equal("persisted mobile terms", plan.GetProperty("interestTerms").GetString());
            Assert.Equal(BankLoanPlanVersion.RequiredTermMonths, plan.GetProperty("termMonths").GetInt32());

            var approval = application.GetProperty("bankApproval");
            Assert.Equal("tenant-bank-provider", approval.GetProperty("provider").GetString());
            Assert.Equal(nameof(BankApprovalDecisionStatus.Approved), approval.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.String, approval.GetProperty("maximumEligibleLoanRial").ValueKind);
            Assert.Equal("1234567890123456", approval.GetProperty("maximumEligibleLoanRial").GetString());
            Assert.Equal(JsonValueKind.String, approval.GetProperty("approvedLoanRial").ValueKind);
            Assert.Equal("1234567890123456", approval.GetProperty("approvedLoanRial").GetString());
            Assert.Equal("approved_for_mobile_bootstrap", approval.GetProperty("reasonCode").GetString());

            var allocation = application.GetProperty("fundingAllocation");
            Assert.Equal(contractId, allocation.GetProperty("contractId").GetGuid());
            Assert.Equal("mobile-bank", allocation.GetProperty("bankId").GetString());
            Assert.Equal("2234567890123456", allocation.GetProperty("fullDepositEquivalentRial").GetString());
            Assert.Equal("1234567890123456", allocation.GetProperty("maximumEligibleLoanRial").GetString());
            Assert.Equal("1234567890123456", allocation.GetProperty("bankApprovedLoanRial").GetString());
            Assert.Equal("1000000000000000", allocation.GetProperty("tenantContributionRial").GetString());
            Assert.DoesNotContain("unrelated", application.GetRawText(), StringComparison.OrdinalIgnoreCase);

            var contracts = root.GetProperty("contracts");
            var contract = Assert.Single(
                contracts.EnumerateArray(),
                item => item.GetProperty("contractId").GetGuid() == contractId);
            Assert.Equal("Tenant", contract.GetProperty("role").GetString());
            Assert.Equal("99999999", contract.GetProperty("monthlyRentRial").GetString());
            var terms = contract.GetProperty("terms");
            Assert.Equal("Persian", terms.GetProperty("calendar").GetString());
            Assert.Equal(1405, terms.GetProperty("persianStartYear").GetInt32());
            Assert.Equal(7, terms.GetProperty("persianStartMonth").GetInt32());
            Assert.Equal(15, terms.GetProperty("persianStartDay").GetInt32());
            Assert.Equal(12, terms.GetProperty("termMonths").GetInt32());
            Assert.Equal(JsonValueKind.String, terms.GetProperty("cashDepositRial").ValueKind);
            Assert.Equal("2234564556790156", terms.GetProperty("cashDepositRial").GetString());
            Assert.Equal("2234567890123456", terms.GetProperty("fullDepositEquivalentRial").GetString());
            Assert.DoesNotContain("owned-owner-beneficiary", terms.GetRawText());
            Assert.DoesNotContain("trusted-mobile-contract-source", terms.GetRawText());
            Assert.DoesNotContain(
                contracts.EnumerateArray(),
                item => item.GetProperty("contractId").GetGuid() == unrelatedContractId);

            var payments = root.GetProperty("payments");
            var payment = Assert.Single(
                payments.EnumerateArray(),
                item => item.GetProperty("paymentInstructionId").GetGuid() == paymentId);
            Assert.Equal(contractId, payment.GetProperty("contractId").GetGuid());
            Assert.Equal(2, payment.GetProperty("contractMonthNumber").GetInt32());
            Assert.Equal("OwnerPayment", payment.GetProperty("kind").GetString());
            Assert.Equal(nameof(PaymentInstructionStatus.Pending), payment.GetProperty("status").GetString());

            var amount = payment.GetProperty("amountRial");
            Assert.Equal(JsonValueKind.String, amount.ValueKind);
            Assert.Equal("1234567890123456.78", amount.GetString());
            Assert.DoesNotContain(
                payments.EnumerateArray(),
                item => item.GetProperty("paymentInstructionId").GetGuid() == unrelatedPaymentId);

            // Real owner OIDC subject sees both of their contracts, including
            // one without a terms snapshot, but no other owner's contract,
            // no tenant payment instructions and no tenant application data.
            using var ownerClient = _factory.CreateAuthenticatedClient($"mobile-owner-{ownerId:D}");
            var ownerResponse = await ownerClient.GetAsync("/api/v1/mobile/bootstrap");
            Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
            using var ownerDocument = JsonDocument.Parse(await ownerResponse.Content.ReadAsStringAsync());
            var ownerRoot = ownerDocument.RootElement;
            Assert.Equal(ownerId, ownerRoot.GetProperty("userId").GetGuid());
            Assert.Equal(JsonValueKind.Null, ownerRoot.GetProperty("latestCreditApplication").ValueKind);
            Assert.Empty(ownerRoot.GetProperty("payments").EnumerateArray());
            var ownerContracts = ownerRoot.GetProperty("contracts").EnumerateArray().ToArray();
            Assert.Equal(2, ownerContracts.Length);
            Assert.All(ownerContracts, item => Assert.Equal("Owner", item.GetProperty("role").GetString()));
            var fundedOwnerContract = Assert.Single(
                ownerContracts,
                item => item.GetProperty("contractId").GetGuid() == contractId);
            Assert.Equal("2234567890123456",
                fundedOwnerContract.GetProperty("terms").GetProperty("fullDepositEquivalentRial").GetString());
            Assert.Equal("99999999", fundedOwnerContract.GetProperty("monthlyRentRial").GetString());
            var withoutTerms = Assert.Single(
                ownerContracts,
                item => item.GetProperty("contractId").GetGuid() == unrelatedContractId);
            Assert.Equal(JsonValueKind.Null, withoutTerms.GetProperty("terms").ValueKind);
            Assert.Equal(JsonValueKind.Null, withoutTerms.GetProperty("monthlyRentRial").ValueKind);
            Assert.DoesNotContain(ownerContracts,
                item => item.GetProperty("contractId").GetGuid() == otherOwnerContractId);
            Assert.DoesNotContain("tenant-bank-provider", ownerRoot.GetRawText());

            using var otherOwner = _factory.CreateAuthenticatedClient($"mobile-other-owner-{otherOwnerId:D}");
            var otherOwnerResponse = await otherOwner.GetAsync("/api/v1/mobile/bootstrap");
            Assert.Equal(HttpStatusCode.OK, otherOwnerResponse.StatusCode);
            using var otherOwnerDocument = JsonDocument.Parse(await otherOwnerResponse.Content.ReadAsStringAsync());
            var otherOwnerRoot = otherOwnerDocument.RootElement;
            var onlyOtherOwnerContract = Assert.Single(otherOwnerRoot.GetProperty("contracts").EnumerateArray());
            Assert.Equal(otherOwnerContractId, onlyOtherOwnerContract.GetProperty("contractId").GetGuid());
            Assert.Equal("Owner", onlyOtherOwnerContract.GetProperty("role").GetString());
            Assert.Equal(JsonValueKind.Null, onlyOtherOwnerContract.GetProperty("terms").ValueKind);
            Assert.Empty(otherOwnerRoot.GetProperty("payments").EnumerateArray());

            using var unknown = _factory.CreateAuthenticatedClient($"mobile-unknown-{Guid.NewGuid():D}");
            var forbidden = await unknown.GetAsync("/api/v1/mobile/bootstrap");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            // One shared account: role is derived from the contract join rather
            // than a caller-supplied tenant/owner selector.
            var tenantHistoryResponse = await client.GetAsync("/api/v1/customer/financial-activity");
            Assert.Equal(HttpStatusCode.OK, tenantHistoryResponse.StatusCode);
            using var tenantHistory = JsonDocument.Parse(await tenantHistoryResponse.Content.ReadAsStringAsync());
            var bankItem = Assert.Single(tenantHistory.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(bankPaymentId, bankItem.GetProperty("paymentInstructionId").GetGuid());
            Assert.Equal("Tenant", bankItem.GetProperty("role").GetString());
            Assert.Equal("BankInterest", bankItem.GetProperty("kind").GetString());
            Assert.Equal("Succeeded", bankItem.GetProperty("status").GetString());
            Assert.True(bankItem.GetProperty("requiresReconciliation").GetBoolean());
            Assert.Equal("1234567890123456.78", bankItem.GetProperty("amountRial").GetString());
            Assert.DoesNotContain("private-bank-beneficiary", tenantHistory.RootElement.GetRawText());
            Assert.DoesNotContain(paymentId.ToString(), tenantHistory.RootElement.GetRawText());

            // Explicitly scoped history never falls back to another contract.
            var scopedPath=$"/api/v1/customer/financial-activity?page=1&pageSize=1&contractId={contractId:D}";
            using (var tenantScoped = await client.GetAsync(scopedPath))
            {
                Assert.Equal(HttpStatusCode.OK, tenantScoped.StatusCode);
                using var doc=JsonDocument.Parse(await tenantScoped.Content.ReadAsStringAsync());
                Assert.Equal(contractId, Assert.Single(doc.RootElement.GetProperty("items").EnumerateArray()).GetProperty("contractId").GetGuid());
                Assert.False(doc.RootElement.GetProperty("hasMore").GetBoolean());
            }
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(scopedPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync(scopedPath)).StatusCode);
            using (var emptyScope = await client.GetAsync($"/api/v1/customer/financial-activity?contractId={unrelatedContractId:D}"))
            {
                Assert.Equal(HttpStatusCode.NotFound, emptyScope.StatusCode);
            }
            var ownerHistoryResponse = await ownerClient.GetAsync("/api/v1/customer/financial-activity?page=1&pageSize=1");
            Assert.Equal(HttpStatusCode.OK, ownerHistoryResponse.StatusCode);
            using var ownerHistory = JsonDocument.Parse(await ownerHistoryResponse.Content.ReadAsStringAsync());
            Assert.True(ownerHistory.RootElement.GetProperty("hasMore").GetBoolean());
            var firstReceipt = Assert.Single(ownerHistory.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(unrelatedPaymentId, firstReceipt.GetProperty("paymentInstructionId").GetGuid());
            Assert.Equal("Owner", firstReceipt.GetProperty("role").GetString());
            Assert.Equal("OwnerPayment", firstReceipt.GetProperty("kind").GetString());
            using (var ownerScoped = await ownerClient.GetAsync(scopedPath))
            {
                Assert.Equal(HttpStatusCode.OK, ownerScoped.StatusCode);
                using var ownerDoc = JsonDocument.Parse(await ownerScoped.Content.ReadAsStringAsync());
                var owned=Assert.Single(ownerDoc.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(paymentId, owned.GetProperty("paymentInstructionId").GetGuid());
                Assert.False(owned.GetProperty("requiresReconciliation").GetBoolean());
            }
            var secondPage = await ownerClient.GetAsync("/api/v1/customer/financial-activity?page=2&pageSize=1");
            Assert.Equal(HttpStatusCode.OK, secondPage.StatusCode);
            using var secondHistory = JsonDocument.Parse(await secondPage.Content.ReadAsStringAsync());
            Assert.False(secondHistory.RootElement.GetProperty("hasMore").GetBoolean());
            Assert.Equal(paymentId, Assert.Single(secondHistory.RootElement.GetProperty("items").EnumerateArray())
                .GetProperty("paymentInstructionId").GetGuid());
            Assert.DoesNotContain(bankPaymentId.ToString(), secondHistory.RootElement.GetRawText());

            using var unrelatedTenant = _factory.CreateAuthenticatedClient($"mobile-unrelated-{unrelatedTenantId:D}");
            var reversedResponse = await unrelatedTenant.GetAsync("/api/v1/customer/financial-activity");
            Assert.Equal(HttpStatusCode.OK, reversedResponse.StatusCode);
            using var reversedHistory = JsonDocument.Parse(await reversedResponse.Content.ReadAsStringAsync());
            var reversedItem = Assert.Single(reversedHistory.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(reversedBankPaymentId, reversedItem.GetProperty("paymentInstructionId").GetGuid());
            Assert.Equal("Reversed", reversedItem.GetProperty("status").GetString());

            var emptyResponse = await otherOwner.GetAsync("/api/v1/customer/financial-activity");
            Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
            using var emptyHistory = JsonDocument.Parse(await emptyResponse.Content.ReadAsStringAsync());
            Assert.Empty(emptyHistory.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync("/api/v1/customer/financial-activity")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/customer/financial-activity?page=0")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/customer/financial-activity?pageSize=51")).StatusCode);
            // Empty-but-owned scopes remain valid; a different owner's id never does.
            var otherOwnerScopedPath=$"/api/v1/customer/financial-activity?contractId={otherOwnerContractId:D}";
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(otherOwnerScopedPath)).StatusCode);
            using (var emptyOwnedScope=await otherOwner.GetAsync(otherOwnerScopedPath))
            {
                Assert.Equal(HttpStatusCode.OK,emptyOwnedScope.StatusCode);
                using var doc=JsonDocument.Parse(await emptyOwnedScope.Content.ReadAsStringAsync());
                Assert.Empty(doc.RootElement.GetProperty("items").EnumerateArray());
                Assert.False(doc.RootElement.GetProperty("hasMore").GetBoolean());
            }
            var monthlyPath = $"/api/v1/customer/contracts/{contractId:D}/monthly-progress";
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(monthlyPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync(monthlyPath)).StatusCode);
            using (var tenantMonthlyResponse = await client.GetAsync(monthlyPath))
            using (var ownerMonthlyResponse = await ownerClient.GetAsync(monthlyPath))
            {
                Assert.Equal(HttpStatusCode.OK, tenantMonthlyResponse.StatusCode);
                Assert.Equal(HttpStatusCode.OK, ownerMonthlyResponse.StatusCode);
                using var tenantMonths = JsonDocument.Parse(await tenantMonthlyResponse.Content.ReadAsStringAsync());
                using var ownerMonths = JsonDocument.Parse(await ownerMonthlyResponse.Content.ReadAsStringAsync());
                Assert.Equal("Tenant", tenantMonths.RootElement.GetProperty("role").GetString());
                Assert.Equal("Owner", ownerMonths.RootElement.GetProperty("role").GetString());
                Assert.DoesNotContain("private-", tenantMonths.RootElement.GetRawText());
                Assert.DoesNotContain("private-", ownerMonths.RootElement.GetRawText());
                var tenantInstruction = tenantMonths.RootElement.GetProperty("months").EnumerateArray()
                    .SelectMany(row => row.GetProperty("payments").EnumerateArray())
                    .Single(p => p.GetProperty("paymentInstructionId").GetGuid() == bankPaymentId);
                Assert.Equal("Succeeded", tenantInstruction.GetProperty("status").GetString());
                Assert.Equal("1234567890123456.78", tenantInstruction.GetProperty("amountRial").GetString());
                Assert.True(tenantInstruction.GetProperty("requiresReconciliation").GetBoolean());
                var tenantRows = tenantMonths.RootElement.GetProperty("months").EnumerateArray().ToArray();
                var ownerRows = ownerMonths.RootElement.GetProperty("months").EnumerateArray().ToArray();
                Assert.Equal(tenantRows.Length, ownerRows.Length);
                Assert.Contains(tenantRows, row => row.GetProperty("payments").EnumerateArray()
                    .Any(p => p.GetProperty("paymentInstructionId").GetGuid() == bankPaymentId));
                Assert.DoesNotContain(tenantRows, row => row.GetProperty("payments").EnumerateArray()
                    .Any(p => p.GetProperty("paymentInstructionId").GetGuid() == paymentId));
                Assert.Contains(ownerRows, row => row.GetProperty("payments").EnumerateArray()
                    .Any(p => p.GetProperty("paymentInstructionId").GetGuid() == paymentId));
            }
            var lifecyclePath = $"/api/v1/customer/contracts/{contractId:D}/financial-lifecycle";
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(lifecyclePath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync(lifecyclePath)).StatusCode);
            async Task<JsonDocument> ReadLifecycle(HttpClient caller)
            {
                var response = await caller.GetAsync(lifecyclePath);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            using (var tenantLifecycle = await ReadLifecycle(client))
            using (var ownerLifecycle = await ReadLifecycle(ownerClient))
            {
                Assert.Equal("Tenant", tenantLifecycle.RootElement.GetProperty("role").GetString());
                Assert.Equal("Owner", ownerLifecycle.RootElement.GetProperty("role").GetString());
                Assert.Equal(1, tenantLifecycle.RootElement.GetProperty("ownPaymentsAwaitingReconciliationCount").GetInt32());
                Assert.Equal(0, ownerLifecycle.RootElement.GetProperty("ownPaymentsAwaitingReconciliationCount").GetInt32());
                Assert.Equal(tenantLifecycle.RootElement.GetProperty("recordedMonthCount").GetInt32(),
                    ownerLifecycle.RootElement.GetProperty("recordedMonthCount").GetInt32());
                Assert.Equal(JsonValueKind.Null, tenantLifecycle.RootElement.GetProperty("cancellationSettlementStatus").ValueKind);
                Assert.Equal(JsonValueKind.Null, ownerLifecycle.RootElement.GetProperty("cancellationCompletedAtUtc").ValueKind);
                Assert.DoesNotContain("private-", tenantLifecycle.RootElement.GetRawText());
                Assert.DoesNotContain("private-", ownerLifecycle.RootElement.GetRawText());
            }
            var fundingPath = $"/api/v1/customer/contracts/{contractId:D}/funding-status";
            async Task<JsonDocument> ReadFunding(HttpClient caller)
            {
                var response = await caller.GetAsync(fundingPath);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(fundingPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync(fundingPath)).StatusCode);
            using (var initial = await ReadFunding(client))
            {
                Assert.Equal("Tenant", initial.RootElement.GetProperty("role").GetString());
                Assert.Equal("NotStarted", initial.RootElement.GetProperty("contribution").GetProperty("status").GetString());
                Assert.Equal("Unavailable", initial.RootElement.GetProperty("arrears").GetProperty("status").GetString());
                Assert.Equal("1000000000000000", initial.RootElement.GetProperty("contribution").GetProperty("amountRial").GetString());
                Assert.Equal(JsonValueKind.Null, initial.RootElement.GetProperty("ownerSettlement").ValueKind);
            }
            using (var initialOwner = await ReadFunding(ownerClient))
            {
                Assert.Equal("Owner", initialOwner.RootElement.GetProperty("role").GetString());
                Assert.Equal(JsonValueKind.Null, initialOwner.RootElement.GetProperty("contribution").ValueKind);
                Assert.Equal(JsonValueKind.Null, initialOwner.RootElement.GetProperty("ownerSettlement").ValueKind);
            }

            // Normal settlement is a read-only, role-bound snapshot. Reading it never
            // creates a bank transfer, journal, or normal settlement record.
            var normalPath = $"/api/v1/customer/contracts/{contractId:D}/normal-settlement-status";
            Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(normalPath)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync(normalPath)).StatusCode);
            using (var beforeTenant = await client.GetAsync(normalPath))
            using (var beforeOwner = await ownerClient.GetAsync(normalPath))
            {
                Assert.Equal(HttpStatusCode.OK, beforeTenant.StatusCode);
                Assert.Equal(HttpStatusCode.OK, beforeOwner.StatusCode);
                using var tenantDoc = JsonDocument.Parse(await beforeTenant.Content.ReadAsStringAsync());
                using var ownerDoc = JsonDocument.Parse(await beforeOwner.Content.ReadAsStringAsync());
                Assert.Equal("Tenant", tenantDoc.RootElement.GetProperty("role").GetString());
                Assert.Equal("Owner", ownerDoc.RootElement.GetProperty("role").GetString());
                Assert.Equal("NotStarted", tenantDoc.RootElement.GetProperty("bankReturnStatus").GetString());
                Assert.Equal(JsonValueKind.Null, ownerDoc.RootElement.GetProperty("bankPrincipalRial").ValueKind);
                Assert.Equal(JsonValueKind.Null, ownerDoc.RootElement.GetProperty("tenantResidualRial").ValueKind);
            }
            await using (var beforeScope = _factory.Services.CreateAsyncScope())
            {
                var db = beforeScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                Assert.False(await db.NormalSettlements.AnyAsync(x => x.ContractId == contractId));
            }
            // Use an isolated pending state fixture, not a financial transfer:
            // verify exact amounts and hiding of the tenant residual from Owner.
            var normalId=Guid.NewGuid();
            await using (var pendingScope = _factory.Services.CreateAsyncScope())
            {
                var db = pendingScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                var contractRow=await db.LeaseContracts.SingleAsync(x=>x.Id==contractId);
                contractRow.Status=LeaseContractStatus.SettlementPending;
                db.NormalSettlements.Add(new NormalSettlementRow {
                    Id=normalId, ContractId=contractId, TenantUserId=tenantId,
                    BankId="private-bank-id", FundReference="private-fund-id",
                    BankPrincipalAmountRial=1234567890123456.78m,
                    BankPrincipalStatus=NormalSettlementTransferStatus.Unknown,
                    TenantResidualAmountRial=1000000000000000m,
                    TenantResidualStatus=NormalSettlementTransferStatus.Pending,
                    CreatedAtUtc=now, UpdatedAtUtc=now
                });
                await db.SaveChangesAsync();
            }
            using (var pendingTenant = await client.GetAsync(normalPath))
            using (var pendingOwner = await ownerClient.GetAsync(normalPath))
            {
                Assert.Equal(HttpStatusCode.OK,pendingTenant.StatusCode);
                Assert.Equal(HttpStatusCode.OK,pendingOwner.StatusCode);
                using var tenantDoc=JsonDocument.Parse(await pendingTenant.Content.ReadAsStringAsync());
                using var ownerDoc=JsonDocument.Parse(await pendingOwner.Content.ReadAsStringAsync());
                Assert.Equal("SettlementPending",tenantDoc.RootElement.GetProperty("contractStatus").GetString());
                Assert.Equal("Unknown",tenantDoc.RootElement.GetProperty("bankReturnStatus").GetString());
                Assert.Equal("1234567890123456.78",tenantDoc.RootElement.GetProperty("bankPrincipalRial").GetString());
                Assert.Equal("1000000000000000",tenantDoc.RootElement.GetProperty("tenantResidualRial").GetString());
                Assert.Equal("Pending",tenantDoc.RootElement.GetProperty("tenantResidualStatus").GetString());
                Assert.Equal(JsonValueKind.Null,ownerDoc.RootElement.GetProperty("bankPrincipalRial").ValueKind);
                Assert.Equal(JsonValueKind.Null,ownerDoc.RootElement.GetProperty("tenantResidualStatus").ValueKind);
                Assert.Equal(JsonValueKind.Null,ownerDoc.RootElement.GetProperty("tenantResidualRial").ValueKind);
                Assert.DoesNotContain("private-",tenantDoc.RootElement.GetRawText());
                Assert.DoesNotContain("private-",ownerDoc.RootElement.GetRawText());
            }
            // Read projection for a completed settlement: only the tenant sees
            // principal/residual amounts; owner may see completion and bank status.
            // This is a read fixture, not evidence that a provider transfer occurred.
            await using (var completedScope = _factory.Services.CreateAsyncScope())
            {
                var db = completedScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                var contractRow = await db.LeaseContracts.SingleAsync(x => x.Id == contractId);
                var normalRow = await db.NormalSettlements.SingleAsync(x => x.Id == normalId);
                contractRow.Status = LeaseContractStatus.Settled;
                normalRow.BankPrincipalStatus = NormalSettlementTransferStatus.Succeeded;
                normalRow.TenantResidualStatus = NormalSettlementTransferStatus.Succeeded;
                normalRow.CompletedAtUtc = now.AddMinutes(1);
                normalRow.UpdatedAtUtc = now.AddMinutes(1);
                await db.SaveChangesAsync();
            }
            using (var completedTenant = await client.GetAsync(normalPath))
            using (var completedOwner = await ownerClient.GetAsync(normalPath))
            {
                Assert.Equal(HttpStatusCode.OK, completedTenant.StatusCode);
                Assert.Equal(HttpStatusCode.OK, completedOwner.StatusCode);
                using var tenantDoc = JsonDocument.Parse(await completedTenant.Content.ReadAsStringAsync());
                using var ownerDoc = JsonDocument.Parse(await completedOwner.Content.ReadAsStringAsync());
                Assert.Equal("Settled", tenantDoc.RootElement.GetProperty("contractStatus").GetString());
                Assert.Equal("Settled", ownerDoc.RootElement.GetProperty("contractStatus").GetString());
                Assert.Equal("Succeeded", tenantDoc.RootElement.GetProperty("bankReturnStatus").GetString());
                Assert.Equal("Succeeded", tenantDoc.RootElement.GetProperty("tenantResidualStatus").GetString());
                Assert.Equal(now.AddMinutes(1), tenantDoc.RootElement.GetProperty("completedAtUtc").GetDateTimeOffset());
                Assert.Equal(now.AddMinutes(1), ownerDoc.RootElement.GetProperty("completedAtUtc").GetDateTimeOffset());
                Assert.Equal(JsonValueKind.Null, ownerDoc.RootElement.GetProperty("bankPrincipalRial").ValueKind);
                Assert.Equal(JsonValueKind.Null, ownerDoc.RootElement.GetProperty("tenantResidualStatus").ValueKind);
                Assert.Equal(JsonValueKind.Null, ownerDoc.RootElement.GetProperty("tenantResidualRial").ValueKind);
                Assert.DoesNotContain("private-", tenantDoc.RootElement.GetRawText());
                Assert.DoesNotContain("private-", ownerDoc.RootElement.GetRawText());
            }
            await using (var resetScope = _factory.Services.CreateAsyncScope())
            {
                var db = resetScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                await db.NormalSettlements.Where(x=>x.Id==normalId).ExecuteDeleteAsync();
                var contractRow=await db.LeaseContracts.SingleAsync(x=>x.Id==contractId);
                contractRow.Status=LeaseContractStatus.Active;
                await db.SaveChangesAsync();
            }

            // Provider success is insufficient without matching ledger evidence.
            await using (var evidenceScope = _factory.Services.CreateAsyncScope())
            {
                var db = evidenceScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                var evidenceAllocation = await db.FundingAllocations.SingleAsync(x => x.ContractId == contractId);
                db.ExternalTransactions.Add(new ExternalTransactionRow {
                    Id = fundingExternalId, Provider = "test-provider", OperationType = "tenant_contribution_funding",
                    AggregateType = "LeaseContract", AggregateId = contractId, AmountRial = tenantContributionRial,
                    Status = ExternalTransactionStatus.Succeeded, IdempotencyKey = $"test-funding-{contractId}",
                    CreatedAtUtc = now, UpdatedAtUtc = now
                });
                db.TenantContributionFundings.Add(new TenantContributionFundingRow {
                    Id = Guid.NewGuid(), FundingAllocationId = evidenceAllocation.Id, ExternalTransactionId = fundingExternalId,
                    FundReference = "private-fund-reference", CreatedAtUtc = now, UpdatedAtUtc = now
                });
                db.TenantContributions.Add(new TenantContributionRow {
                    ContractId = contractId, FundingAllocationId = evidenceAllocation.Id, InitialAmountRial = tenantContributionRial,
                    FundReference = "private-fund-reference", FundedAtUtc = now
                });
                await db.SaveChangesAsync();
            }
            using (var missing = await ReadFunding(client))
                Assert.Equal("NeedsReview", missing.RootElement.GetProperty("contribution").GetProperty("status").GetString());

            await using (var ledgerScope = _factory.Services.CreateAsyncScope())
            {
                var db = ledgerScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                var evidenceAllocation = await db.FundingAllocations.SingleAsync(x => x.ContractId == contractId);
                db.LedgerAccounts.AddRange(
                    new LedgerAccountRow { Id = debitAccountId, Code = $"test-debit-{contractId}", Name = "Debit", ContractId = contractId, CreatedAtUtc = now },
                    new LedgerAccountRow { Id = creditAccountId, Code = $"test-credit-{contractId}", Name = "Credit", ContractId = contractId, CreatedAtUtc = now });
                db.JournalEntries.Add(new JournalEntryRow {
                    Id = fundingJournalId, ReferenceType = "ExternalTransaction", ReferenceId = fundingExternalId,
                    IdempotencyKey = $"journal:tenant-contribution-funding:{evidenceAllocation.Id:D}:v1", OccurredAtUtc = now, PostedAtUtc = now
                });
                db.JournalLines.AddRange(
                    new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = fundingJournalId, LedgerAccountId = debitAccountId, DebitRial = tenantContributionRial },
                    new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = fundingJournalId, LedgerAccountId = creditAccountId, CreditRial = tenantContributionRial });
                await db.SaveChangesAsync();
            }
            using (var confirmed = await ReadFunding(client))
            {
                Assert.Equal("Confirmed", confirmed.RootElement.GetProperty("contribution").GetProperty("status").GetString());
                Assert.Equal(now, confirmed.RootElement.GetProperty("contribution").GetProperty("confirmedAtUtc").GetDateTimeOffset());
                Assert.DoesNotContain("private-fund-reference", confirmed.RootElement.GetRawText());
            }

            await using (var ownerScope = _factory.Services.CreateAsyncScope())
            {
                var db = ownerScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
                var settlementContract = await db.LeaseContracts.SingleAsync(x => x.Id == contractId);
                settlementContract.Status = LeaseContractStatus.Cancelled;
                db.ExternalTransactions.Add(new ExternalTransactionRow {
                    Id = ownerExternalId, Provider = "test-provider", OperationType = "cancellation_owner_residual_transfer",
                    AggregateType = "LeaseContract", AggregateId = contractId, AmountRial = tenantContributionRial,
                    Status = ExternalTransactionStatus.Succeeded, IdempotencyKey = $"test-owner-{contractId}",
                    ExternalReference = "private-owner-reference", CreatedAtUtc = now, UpdatedAtUtc = now
                });
                db.JournalEntries.Add(new JournalEntryRow {
                    Id = ownerJournalId, ReferenceType = "CancellationSettlement", ReferenceId = settlementId,
                    IdempotencyKey = $"test-owner-journal-{contractId}", OccurredAtUtc = now, PostedAtUtc = now
                });
                db.JournalLines.AddRange(
                    new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = ownerJournalId, LedgerAccountId = creditAccountId, DebitRial = tenantContributionRial },
                    new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = ownerJournalId, LedgerAccountId = debitAccountId, CreditRial = tenantContributionRial });
                db.CancellationSettlements.Add(new CancellationSettlementRow {
                    Id = settlementId, ContractId = contractId, OwnerUserId = ownerId, AmountRial = tenantContributionRial,
                    ExternalTransactionId = ownerExternalId, JournalEntryId = ownerJournalId, ExternalReference = "private-owner-reference",
                    Status = CancellationSettlementStatus.Completed, CreatedAtUtc = now, UpdatedAtUtc = now, CompletedAtUtc = now
                });
                // A reversed original funding journal is never a confirmed funding result.
                db.JournalEntries.Add(new JournalEntryRow {
                    Id = reversalJournalId, ReversalOfJournalEntryId = fundingJournalId, ReferenceType = "ExternalTransaction",
                    ReferenceId = fundingExternalId, IdempotencyKey = $"test-reversal-{contractId}", OccurredAtUtc = now, PostedAtUtc = now
                });
                db.JournalLines.AddRange(
                    new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = reversalJournalId, LedgerAccountId = creditAccountId, DebitRial = tenantContributionRial },
                    new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = reversalJournalId, LedgerAccountId = debitAccountId, CreditRial = tenantContributionRial });
                await db.SaveChangesAsync();
            }
            using (var cancelledTenant = await ReadLifecycle(client))
            using (var cancelledOwner = await ReadLifecycle(ownerClient))
            {
                Assert.Equal("Cancelled", cancelledTenant.RootElement.GetProperty("contractStatus").GetString());
                Assert.Equal("Completed", cancelledTenant.RootElement.GetProperty("cancellationSettlementStatus").GetString());
                Assert.Equal(now, cancelledOwner.RootElement.GetProperty("cancellationCompletedAtUtc").GetDateTimeOffset());
                Assert.DoesNotContain("private-owner-reference", cancelledTenant.RootElement.GetRawText());
            }
            using (var ownerConfirmed = await ReadFunding(ownerClient))
            {
                Assert.Equal("Confirmed", ownerConfirmed.RootElement.GetProperty("ownerSettlement").GetProperty("status").GetString());
                Assert.Equal(JsonValueKind.Null, ownerConfirmed.RootElement.GetProperty("contribution").ValueKind);
                Assert.Equal(JsonValueKind.Null, ownerConfirmed.RootElement.GetProperty("arrears").ValueKind);
                Assert.DoesNotContain("private-owner-reference", ownerConfirmed.RootElement.GetRawText());
            }
            using (var reversedFunding = await ReadFunding(client))
            {
                Assert.Equal("NeedsReview", reversedFunding.RootElement.GetProperty("contribution").GetProperty("status").GetString());
                Assert.Equal("CancellationRequired", reversedFunding.RootElement.GetProperty("arrears").GetProperty("status").GetString());
                Assert.Equal(JsonValueKind.Null, reversedFunding.RootElement.GetProperty("ownerSettlement").ValueKind);
            }

        }
        finally
        {
            await using var cleanupScope = _factory.Services.CreateAsyncScope();
            var db = cleanupScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            // The test database is disposable; never delete posted journal history.
            // If financial evidence was posted, retain the complete GUID-scoped fixture.
            if (!await db.JournalEntries.AsNoTracking().AnyAsync(x => x.Id == fundingJournalId || x.Id == ownerJournalId))
            {
                await db.MonthlyObligationComponents
                    .Where(x => x.PaymentInstructionId == paymentId || x.PaymentInstructionId == unrelatedPaymentId
                        || x.PaymentInstructionId == bankPaymentId || x.PaymentInstructionId == reversedBankPaymentId)
                    .ExecuteDeleteAsync();
                await db.PaymentInstructions
                    .Where(x => x.Id == paymentId || x.Id == unrelatedPaymentId
                        || x.Id == bankPaymentId || x.Id == reversedBankPaymentId)
                    .ExecuteDeleteAsync();
                await db.MonthlyObligations
                    .Where(x => x.Id == obligationId || x.Id == unrelatedObligationId)
                    .ExecuteDeleteAsync();
                await db.CancellationSettlements.Where(x => x.Id == settlementId).ExecuteDeleteAsync();
                await db.TenantContributions.Where(x => x.ContractId == contractId).ExecuteDeleteAsync();
                await db.TenantContributionFundings.Where(x => x.ExternalTransactionId == fundingExternalId).ExecuteDeleteAsync();
                await db.LedgerAccounts.Where(x => x.Id == debitAccountId || x.Id == creditAccountId).ExecuteDeleteAsync();
                await db.ExternalTransactions.Where(x => x.Id == fundingExternalId || x.Id == ownerExternalId).ExecuteDeleteAsync();
                await db.FundingAllocations
                    .Where(x => x.CreditApplicationId == applicationId || x.CreditApplicationId == unrelatedApplicationId)
                    .ExecuteDeleteAsync();
                await db.BankApprovals
                    .Where(x => x.CreditApplicationId == applicationId || x.CreditApplicationId == unrelatedApplicationId)
                    .ExecuteDeleteAsync();
                await db.LeaseContractTerms
                    .Where(x => x.ContractId == contractId)
                    .ExecuteDeleteAsync();
                await db.LeaseContracts
                    .Where(x => x.Id == contractId || x.Id == unrelatedContractId || x.Id == otherOwnerContractId)
                    .ExecuteDeleteAsync();
                await db.CreditApplications
                    .Where(x => x.Id == applicationId || x.Id == unrelatedApplicationId)
                    .ExecuteDeleteAsync();
                await db.BankLoanPlanVersions
                    .Where(x => x.Id == planRowId || x.Id == unrelatedPlanRowId)
                    .ExecuteDeleteAsync();
                await db.Users
                    .Where(x => x.Id == tenantId || x.Id == ownerId || x.Id == otherOwnerId || x.Id == unrelatedTenantId)
                    .ExecuteDeleteAsync();
            }
        }
    }
}
