using System.Data;
using System.Globalization;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Charkhoone.Api.Endpoints;

internal static class AdminDashboardEndpoint
{
    // Called only by the platform-admin + existing pilot exact-sub policy.
    internal static async Task<IResult> ReadAsync(CharkhooneDbContext db, TimeProvider clock,
        IServiceProvider services, IConfiguration config, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var tehran = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");
        var localDate = TimeZoneInfo.ConvertTime(now, tehran).Date;
        var start = new DateTimeOffset(localDate, tehran.GetUtcOffset(localDate)).ToUniversalTime();
        var next = localDate.AddDays(1);
        var end = new DateTimeOffset(next, tehran.GetUtcOffset(next)).ToUniversalTime();
        var upcomingEnd = localDate.AddDays(30);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var openCases = await db.CreditApplications.CountAsync(x =>
            x.Status != CreditApplicationStatus.ApprovedFunded &&
            x.Status != CreditApplicationStatus.Rejected &&
            x.Status != CreditApplicationStatus.Withdrawn &&
            x.Status != CreditApplicationStatus.Expired, ct);
        var todayTransactions = await db.ExternalTransactions.CountAsync(x =>
            x.CreatedAtUtc >= start && x.CreatedAtUtc < end, ct);
        var openReconciliation = await db.PaymentInstructions.CountAsync(x =>
            x.Status == PaymentInstructionStatus.ReconciliationRequired, ct);

        // Only recorded bank principal returns, not a balance or invented liability.
        var partnerReturns = db.ExternalTransactions.Where(x =>
            (x.OperationType == "normal_settlement_bank_principal_return" ||
             x.OperationType == "cancellation_bank_principal_return") &&
            x.Status != ExternalTransactionStatus.Succeeded);
        var pendingPartnerReturns = await partnerReturns.CountAsync(ct);
        var pendingPartnerRial = await partnerReturns.SumAsync(x => (decimal?)x.AmountRial, ct) ?? 0m;

        var completedToday = await db.NormalSettlements.CountAsync(x =>
            x.CompletedAtUtc >= start && x.CompletedAtUtc < end, ct) +
            await db.CancellationSettlements.CountAsync(x =>
            x.CompletedAtUtc >= start && x.CompletedAtUtc < end, ct);

        // Use the immutable captured Persian start + term, not installment due dates.
        var activeContracts = db.LeaseContracts.Where(x => x.Status == LeaseContractStatus.Active);
        var terms = await (from contract in activeContracts
            join term in db.LeaseContractTerms on contract.Id equals term.ContractId
            select new { term.Calendar, term.PersianStartYear, term.PersianStartMonth,
                term.PersianStartDay, term.TermMonths }).ToListAsync(ct);
        var activeCount = await activeContracts.CountAsync(ct);
        int? expiringContracts = terms.Count == activeCount ? 0 : null;
        var persian = new PersianCalendar();
        if (expiringContracts.HasValue)
        {
            foreach (var term in terms)
            {
                if (term.Calendar != "Persian" || term.TermMonths <= 0)
                { expiringContracts = null; break; }
                try
                {
                    var first = persian.ToDateTime(term.PersianStartYear, term.PersianStartMonth,
                        term.PersianStartDay, 0, 0, 0, 0);
                    var expiry = persian.AddMonths(first, term.TermMonths);
                    if (expiry >= localDate && expiry < upcomingEnd) expiringContracts++;
                }
                catch (ArgumentException) { expiringContracts = null; break; }
            }
        }

        int? manualToday = config.GetValue<bool>("ManualPaymentEvidence:Enabled")
            ? await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM manual_payment_evidence WHERE "CreatedAtUtc" >= {start} AND "CreatedAtUtc" < {end}""").SingleAsync(ct)
            : null;

        // Intentionally omit actor, reason, provider payload and customer details.
        var activities = await db.AuditEvents.OrderByDescending(x => x.OccurredAtUtc)
            .ThenByDescending(x => x.Id).Take(10)
            .Select(x => new { x.Id, x.AggregateType, x.AggregateId, x.Action, x.OccurredAtUtc })
            .ToListAsync(ct);
        await tx.CommitAsync(ct);

        DashboardIdentitySummary? identity = null;
        if (services.GetService<PostgresVerifiedMobileRegistry>() is { } registry &&
            config["IdentityOtp:Realm"] is { Length: > 0 } realm)
        {
            try { identity = await registry.ReadDashboardSummaryAsync(realm, start, end, ct); }
            catch (NpgsqlException) { /* independent source unavailable, never report zero */ }
            catch (TimeoutException) { /* independent source unavailable */ }
        }

        return Results.Ok(new
        {
            openCases, todayTransactions, openReconciliation, pendingPartnerReturns,
            pendingPartnerRial = pendingPartnerRial.ToString(CultureInfo.InvariantCulture),
            completedToday, expiringContracts, manualToday,
            registeredCustomers = identity?.RegisteredCustomers,
            unconfirmedOtpSends = identity?.UnconfirmedOtpSends,
            activities,
        });
    }
}
