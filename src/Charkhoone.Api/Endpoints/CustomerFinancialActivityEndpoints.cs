using System.Data;
using System.Globalization;
using System.Security.Claims;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Domain.Contracts;
using Charkhoone.Infrastructure.Persistence.Models;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Read-only, subject-bound financial instructions and evidence. No balance calculation,
// settlement mutation, provider transaction details or recipient identifiers.
public static class CustomerFinancialActivityEndpoints
{
    public static RouteGroupBuilder MapCustomerFinancialActivityEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customer/financial-activity", ReadAsync)
            .RequireAuthorization()
            .WithName("GetCustomerFinancialActivity")
            .Produces<CustomerFinancialActivityPage>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        api.MapGet("/customer/contracts/{contractId:guid}/monthly-progress", ReadMonthlyProgressAsync)
            .RequireAuthorization().WithName("GetCustomerContractMonthlyProgress")
            .Produces<CustomerMonthlyProgress>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/customer/contracts/{contractId:guid}/financial-lifecycle", ReadFinancialLifecycleAsync)
            .RequireAuthorization()
            .WithName("GetCustomerContractFinancialLifecycle")
            .Produces<CustomerContractFinancialLifecycle>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/customer/contracts/{contractId:guid}/funding-status", ReadFundingStatusAsync)
            .RequireAuthorization()
            .WithName("GetCustomerContractFundingStatus")
            .Produces<CustomerContractFundingStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return api;
    }

    private static async Task<IResult> ReadAsync(
        ClaimsPrincipal principal,
        IUserIdentityLookup lookup,
        CharkhooneDbContext db,
        CancellationToken ct,
        int page = 1,
        int pageSize = 25,
        Guid? contractId = null)
    {
        if (page is < 1 or > 10000 || pageSize is < 1 or > 50)
            return Results.BadRequest(new { code = "invalid_pagination" });

        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
        var userId = await lookup.FindInternalUserIdAsync(subject, ct);
        if (userId is null) return Results.Forbid();

        var id = userId.Value;
        // Keep access, selected payment rows, and external reconciliation evidence
        // in one consistent financial snapshot.
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // An explicitly selected contract must be accessible even when it has no payments.
        // Return the same 404 for absent and inaccessible contracts.
        if (contractId.HasValue && !await db.LeaseContracts.AsNoTracking().AnyAsync(
                x => x.Id == contractId.Value && (x.TenantUserId == id || x.OwnerUserId == id), ct))
            return Results.NotFound();
        // A tenant owes the bank-interest component; the owner's own receipt
        // is the OwnerPayment component. Never expose a bank-interest row to
        // a person just because they own the property, and never count the
        // owner component as an additional tenant debit.
        var rows = await (
            from payment in db.PaymentInstructions.AsNoTracking()
            join component in db.MonthlyObligationComponents.AsNoTracking()
                on payment.Id equals component.PaymentInstructionId
            join obligation in db.MonthlyObligations.AsNoTracking()
                on component.MonthlyObligationId equals obligation.Id
            join contract in db.LeaseContracts.AsNoTracking()
                on obligation.ContractId equals contract.Id
            where payment.ObligationId == obligation.Id &&
                (!contractId.HasValue || obligation.ContractId == contractId.Value) &&
                ((contract.TenantUserId == id && component.Kind == MonthlyObligationComponentKind.BankInterest)
                 || (contract.OwnerUserId == id && component.Kind == MonthlyObligationComponentKind.OwnerPayment))
            orderby payment.UpdatedAtUtc descending, payment.Id descending, component.Kind
            select new
            {
                payment.Id,
                obligation.ContractId,
                obligation.ContractMonthNumber,
                component.Kind,
                payment.DueAtUtc,
                payment.AmountRial,
                payment.Status,
                payment.UpdatedAtUtc
            }).Skip((page - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);

        // A successful instruction is not definitive when its external transaction
        // is unknown. Use only paged, role-authorized payment IDs.
        var shownIds = rows.Take(pageSize).Select(x => x.Id).ToArray();
        var unknownExternalIds = await db.ExternalTransactions.AsNoTracking()
            .Where(x => x.AggregateType == "PaymentInstruction" &&
                shownIds.Contains(x.AggregateId) && x.Status == ExternalTransactionStatus.Unknown)
            .Select(x => x.AggregateId).Distinct().ToListAsync(ct);
        var unknownExternal = unknownExternalIds.ToHashSet();
        var items = rows.Take(pageSize).Select(row => new CustomerFinancialActivityItem(
            row.Id, row.ContractId, row.ContractMonthNumber,
            row.Kind == MonthlyObligationComponentKind.BankInterest ? "Tenant" : "Owner",
            row.Kind.ToString(), row.DueAtUtc,
            row.AmountRial.ToString("0.############################", CultureInfo.InvariantCulture),
            row.Status.ToString(), row.UpdatedAtUtc,
            row.Status is PaymentInstructionStatus.Unknown or PaymentInstructionStatus.ReconciliationRequired
                || unknownExternal.Contains(row.Id))).ToArray();
        await snapshot.CommitAsync(ct);
        return Results.Ok(new CustomerFinancialActivityPage(page, pageSize, rows.Count > pageSize, items));
    }
    // Role-specific recorded monthly obligations with no provider or beneficiary identifiers.
    // Unknown external results remain explicitly unresolved, even if a payment instruction appears successful.
    private static async Task<IResult> ReadMonthlyProgressAsync(
        Guid contractId, ClaimsPrincipal principal, IUserIdentityLookup lookup,
        CharkhooneDbContext db, CancellationToken ct)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
        var userId = await lookup.FindInternalUserIdAsync(subject, ct);
        if (userId is null) return Results.Forbid();

        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contract = await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == contractId && (x.TenantUserId == userId.Value || x.OwnerUserId == userId.Value), ct);
        if (contract is null) return Results.NotFound();
        var tenant = contract.TenantUserId == userId.Value;
        var months = await db.MonthlyObligations.AsNoTracking()
            .Where(x => x.ContractId == contractId)
            .OrderBy(x => x.ContractMonthNumber)
            .Select(x => new { x.Id, x.ContractMonthNumber, x.DueAtUtc, x.Status, x.ClosedAtUtc })
            .ToListAsync(ct);
        var obligationIds = months.Select(x => x.Id).ToArray();
        var payments = await (
            from component in db.MonthlyObligationComponents.AsNoTracking()
            join payment in db.PaymentInstructions.AsNoTracking()
                on component.PaymentInstructionId equals payment.Id
            where obligationIds.Contains(component.MonthlyObligationId)
                && payment.ObligationId == component.MonthlyObligationId
                && (tenant ? component.Kind == MonthlyObligationComponentKind.BankInterest
                           : component.Kind == MonthlyObligationComponentKind.OwnerPayment)
            select new { component.MonthlyObligationId, payment.Id, payment.Status, payment.AmountRial })
            .ToListAsync(ct);
        var paymentIds = payments.Select(x => x.Id).ToArray();
        var unknownPaymentIds = await db.ExternalTransactions.AsNoTracking()
            .Where(x => x.AggregateType == "PaymentInstruction" && paymentIds.Contains(x.AggregateId)
                && x.Status == ExternalTransactionStatus.Unknown)
            .Select(x => x.AggregateId).Distinct().ToListAsync(ct);
        var unknownSet = unknownPaymentIds.ToHashSet();
        var byMonth = payments.GroupBy(x => x.MonthlyObligationId)
            .ToDictionary(x => x.Key, x => x.ToArray());
        var result = months.Select(month =>
        {
            var components = byMonth.TryGetValue(month.Id, out var matches) ? matches : [];
            return new CustomerMonthlyProgressItem(
                month.ContractMonthNumber, month.DueAtUtc, month.Status.ToString(),
                month.ClosedAtUtc,
                components.Select(x => new CustomerMonthlyPaymentStatus(
                    x.Id, x.Status.ToString(),
                    x.AmountRial.ToString("0.############################", CultureInfo.InvariantCulture),
                    x.Status is PaymentInstructionStatus.Unknown or PaymentInstructionStatus.ReconciliationRequired
                        || unknownSet.Contains(x.Id))).ToArray());
        }).ToArray();
        await snapshot.CommitAsync(ct);
        return Results.Ok(new CustomerMonthlyProgress(
            contractId, tenant ? "Tenant" : "Owner", contract.Status.ToString(), result));
    }

    // A snapshot of recorded funding and cancellation receipts, not an instruction
    // to collect funds or transfer money. Return only the current party's data.
    // Recorded evidence only: neither maturity eligibility nor a promise of transfer.
    // All reads occur under the same PostgreSQL snapshot; the path has no financial writes.
    private static async Task<IResult> ReadFinancialLifecycleAsync(
        Guid contractId, ClaimsPrincipal principal, IUserIdentityLookup lookup,
        CharkhooneDbContext db, CancellationToken ct)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
        var userId = await lookup.FindInternalUserIdAsync(subject, ct);
        if (userId is null) return Results.Forbid();

        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contract = await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == contractId && (x.TenantUserId == userId.Value || x.OwnerUserId == userId.Value), ct);
        if (contract is null) return Results.NotFound();
        var tenant = contract.TenantUserId == userId.Value;

        var monthRows = await db.MonthlyObligations.AsNoTracking()
            .Where(x => x.ContractId == contractId)
            .Select(x => new { x.ContractMonthNumber, x.DueAtUtc, x.ClosedAtUtc })
            .ToListAsync(ct);
        var cancellation = await db.CancellationSettlements.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractId == contractId && x.OwnerUserId == contract.OwnerUserId, ct);
        var coveragePending = await db.CoveragePayments.AsNoTracking()
            .CountAsync(x => x.ContractId == contractId && x.Status != CoveragePaymentStatus.Succeeded, ct);
        var lostReturnOpen = await db.LostFundReturns.AsNoTracking()
            .CountAsync(x => x.ContractId == contractId && x.CalculatedReturnRial == null, ct);

        // Only count instructions belonging to the caller's own financial role.
        var reconciliationCount = await (
            from payment in db.PaymentInstructions.AsNoTracking()
            join component in db.MonthlyObligationComponents.AsNoTracking()
                on payment.Id equals component.PaymentInstructionId
            join obligation in db.MonthlyObligations.AsNoTracking()
                on component.MonthlyObligationId equals obligation.Id
            where obligation.ContractId == contractId && payment.ObligationId == obligation.Id
                && (tenant ? component.Kind == MonthlyObligationComponentKind.BankInterest
                           : component.Kind == MonthlyObligationComponentKind.OwnerPayment)
                && (payment.Status == PaymentInstructionStatus.Unknown
                    || payment.Status == PaymentInstructionStatus.ReconciliationRequired
                    || db.ExternalTransactions.AsNoTracking().Any(external =>
                        external.AggregateType == "PaymentInstruction" && external.AggregateId == payment.Id
                        && external.Status == ExternalTransactionStatus.Unknown))
            select payment.Id).Distinct().CountAsync(ct);

        await snapshot.CommitAsync(ct);
        return Results.Ok(new CustomerContractFinancialLifecycle(
            contractId,
            tenant ? "Tenant" : "Owner",
            contract.Status.ToString(),
            monthRows.Count,
            monthRows.Count(x => x.ClosedAtUtc is not null),
            monthRows.Count(x => x.ClosedAtUtc is null),
            monthRows.Count == 0 ? null : monthRows.Max(x => x.DueAtUtc),
            reconciliationCount,
            coveragePending,
            lostReturnOpen,
            cancellation?.Status.ToString(),
            cancellation?.CompletedAtUtc));
    }

    private static async Task<IResult> ReadFundingStatusAsync(
        Guid contractId, ClaimsPrincipal principal, IUserIdentityLookup lookup,
        CharkhooneDbContext db, TimeProvider timeProvider, CancellationToken ct)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
        var userId = await lookup.FindInternalUserIdAsync(subject, ct);
        if (userId is null) return Results.Forbid();

        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var contract = await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == contractId && (x.TenantUserId == userId.Value || x.OwnerUserId == userId.Value), ct);
        if (contract is null) return Results.NotFound();

        var tenant = contract.TenantUserId == userId.Value;
        var contribution = tenant ? await ReadContributionAsync(db, contract, ct) : null;
        var settlement = !tenant ? await ReadOwnerSettlementAsync(db, contract, ct) : null;
        var arrears = tenant ? await EfTenantArrearsRepaymentService.ReadCustomerArrearsAsync(
            db, contractId, userId.Value, timeProvider.GetUtcNow(), ct) : null;
        await snapshot.CommitAsync(ct);
        var arrearsResponse = arrears is null ? null : new CustomerArrearsStatus(
            arrears.Status, arrears.ConsecutiveMissedMonths, arrears.CancellationRequired,
            MoneyText(arrears.PrincipalRial), MoneyText(arrears.LostFundReturnRial), MoneyText(arrears.TotalRial), arrears.QuoteAtUtc);
        return Results.Ok(new CustomerContractFundingStatus(contractId, tenant ? "Tenant" : "Owner", contribution, settlement,
            contract.Status.ToString(), arrearsResponse));
    }

    private static async Task<CustomerFundingEvidence?> ReadContributionAsync(
        CharkhooneDbContext db, LeaseContractRow contract, CancellationToken ct)
    {
        var allocation = await db.FundingAllocations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractId == contract.Id && x.CreditApplicationId == contract.CreditApplicationId, ct);
        if (allocation is null) return null;
        var amount = allocation.TenantContributionRial;
        var funding = await db.TenantContributionFundings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.FundingAllocationId == allocation.Id, ct);
        var contribution = await db.TenantContributions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractId == contract.Id, ct);

        if (amount == 0m)
            return Evidence(amount, funding is null && contribution is null ? "NotRequired" : "NeedsReview");
        if (funding is null)
            return Evidence(amount, contribution is null ? "NotStarted" : "NeedsReview");

        var external = await db.ExternalTransactions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == funding.ExternalTransactionId, ct);
        if (!MatchesExternal(external, contract.Id, amount, "tenant_contribution_funding"))
            return Evidence(amount, "NeedsReview");
        if (external!.Status != ExternalTransactionStatus.Succeeded)
            return Evidence(amount, contribution is null ? external.Status.ToString() : "NeedsReview");

        if (contribution is null || contribution.FundingAllocationId != allocation.Id ||
            contribution.InitialAmountRial != amount || string.IsNullOrWhiteSpace(funding.FundReference) ||
            contribution.FundReference != funding.FundReference)
            return Evidence(amount, "NeedsReview");

        var journal = await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(x =>
            x.IdempotencyKey == $"journal:tenant-contribution-funding:{allocation.Id:D}:v1", ct);
        return await HasPostedEvidenceAsync(db, journal, "ExternalTransaction", external.Id, amount, ct)
            ? Evidence(amount, "Confirmed", contribution.FundedAtUtc)
            : Evidence(amount, "NeedsReview");
    }

    private static async Task<CustomerFundingEvidence?> ReadOwnerSettlementAsync(
        CharkhooneDbContext db, LeaseContractRow contract, CancellationToken ct)
    {
        var settlement = await db.CancellationSettlements.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractId == contract.Id && x.OwnerUserId == contract.OwnerUserId, ct);
        if (settlement is null) return null;
        var amount = settlement.AmountRial;
        if (settlement.Status != CancellationSettlementStatus.Completed)
            return Evidence(amount, settlement.Status.ToString());
        if (contract.Status != LeaseContractStatus.Cancelled || settlement.CompletedAtUtc is null)
            return Evidence(amount, "NeedsReview");
        var journal = await db.JournalEntries.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == settlement.JournalEntryId, ct);
        // A zero residual can legitimately have no transfer or journal. Do not
        // label it a successful payout; no owner transfer was required.
        if (amount == 0m && settlement.ExternalTransactionId is null)
            return (settlement.JournalEntryId is null ||
                await HasPostedEvidenceAsync(db, journal, "CancellationSettlement", settlement.Id, 0m, ct))
                ? Evidence(amount, "NotRequired") : Evidence(amount, "NeedsReview");

        var external = await db.ExternalTransactions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == settlement.ExternalTransactionId, ct);
        if (!MatchesExternal(external, contract.Id, amount, "cancellation_owner_residual_transfer") ||
            external!.Status != ExternalTransactionStatus.Succeeded ||
            string.IsNullOrWhiteSpace(settlement.ExternalReference) ||
            external.ExternalReference?.Trim() != settlement.ExternalReference ||
            !await HasPostedEvidenceAsync(db, journal, "CancellationSettlement", settlement.Id, amount, ct))
            return Evidence(amount, "NeedsReview");

        return Evidence(amount, "Confirmed", settlement.CompletedAtUtc);
    }

    private static bool MatchesExternal(ExternalTransactionRow? row, Guid contractId, decimal amount, string operation) =>
        row is not null && amount > 0m && row.AggregateType == "LeaseContract" &&
        row.AggregateId == contractId && row.Currency == "IRR" &&
        row.OperationType == operation && row.AmountRial == amount;

    private static async Task<bool> HasPostedEvidenceAsync(CharkhooneDbContext db,
        JournalEntryRow? journal, string referenceType, Guid referenceId, decimal minimumAmount, CancellationToken ct)
    {
        if (journal is null || journal.ReferenceType != referenceType || journal.ReferenceId != referenceId ||
            journal.ReversalOfJournalEntryId is not null ||
            await db.JournalEntries.AsNoTracking().AnyAsync(x => x.ReversalOfJournalEntryId == journal.Id, ct))
            return false;
        var lines = await db.JournalLines.AsNoTracking().Where(x => x.JournalEntryId == journal.Id)
            .Select(x => new { x.DebitRial, x.CreditRial }).ToListAsync(ct);
        var debit = lines.Sum(x => x.DebitRial);
        return lines.Count >= 2 && debit > 0m && debit >= minimumAmount && debit == lines.Sum(x => x.CreditRial);
    }

    private static string? MoneyText(decimal? value) =>
        value?.ToString("0.############################", CultureInfo.InvariantCulture);

    private static CustomerFundingEvidence Evidence(decimal amount, string status, DateTimeOffset? confirmed = null) =>
        new(amount.ToString("0.############################", CultureInfo.InvariantCulture), status, confirmed);

}

public sealed record CustomerFinancialActivityPage(
    int Page, int PageSize, bool HasMore, IReadOnlyList<CustomerFinancialActivityItem> Items);
public sealed record CustomerFinancialActivityItem(
    Guid PaymentInstructionId, Guid ContractId, int ContractMonthNumber,
    string Role, string Kind, DateTimeOffset DueAtUtc, string AmountRial,
    string Status, DateTimeOffset UpdatedAtUtc, bool RequiresReconciliation);

public sealed record CustomerContractFundingStatus(
    Guid ContractId, string Role, CustomerFundingEvidence? Contribution, CustomerFundingEvidence? OwnerSettlement,
    string ContractStatus, CustomerArrearsStatus? Arrears);
public sealed record CustomerFundingEvidence(string AmountRial, string Status, DateTimeOffset? ConfirmedAtUtc);

public sealed record CustomerArrearsStatus(string Status, int? ConsecutiveMissedMonths, bool? CancellationRequired,
    string? PrincipalRial, string? LostFundReturnRial, string? TotalRial, DateTimeOffset? QuoteAtUtc);

public sealed record CustomerContractFinancialLifecycle(
    Guid ContractId, string Role, string ContractStatus,
    int RecordedMonthCount, int ClosedMonthCount, int UnclosedMonthCount,
    DateTimeOffset? LastRecordedDueAtUtc,
    int OwnPaymentsAwaitingReconciliationCount,
    int UnresolvedCoverageCount, int OpenLostFundReturnCount,
    string? CancellationSettlementStatus, DateTimeOffset? CancellationCompletedAtUtc);

public sealed record CustomerMonthlyProgress(
    Guid ContractId, string Role, string ContractStatus, IReadOnlyList<CustomerMonthlyProgressItem> Months);
public sealed record CustomerMonthlyProgressItem(
    int Month, DateTimeOffset DueAtUtc, string ObligationStatus, DateTimeOffset? ClosedAtUtc,
    IReadOnlyList<CustomerMonthlyPaymentStatus> Payments);
public sealed record CustomerMonthlyPaymentStatus(
    Guid PaymentInstructionId, string Status, string AmountRial, bool RequiresReconciliation);
