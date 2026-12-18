using System.Globalization;
using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Read persisted settlement leg evidence only. No operation changes financial state.
internal static class AdminSettlementEndpoints
{
    internal static async Task<IResult> ListAsync(string? kind, int? page, CharkhooneDbContext db,
        ICancellationBankPrincipalSettlementService bankReturns, HttpContext http, CancellationToken ct)
    {
        var current = page ?? 1;
        const int size = 25;
        if (current < 1 || current > 10000 || kind is not (null or "normal" or "cancellation"))
            return Results.BadRequest();
        http.Response.Headers["Cache-Control"] = "no-store";
        if (kind == "cancellation")
        {
            var rows = await db.CancellationSettlements.AsNoTracking().OrderByDescending(x => x.UpdatedAtUtc)
                .ThenBy(x => x.Id).Skip((current - 1) * size).Take(size + 1).ToListAsync(ct);
            var items = new List<object>();
            foreach (var row in rows.Take(size))
            {
                var bank = await bankReturns.GetAsync(row.ContractId, ct);
                items.Add(new { row.Id, row.ContractId, row.OwnerUserId,
                    ownerAmountRial = Text(row.AmountRial), ownerStatus = row.Status.ToString(),
                    ownerReference = row.ExternalReference, ownerJournalEntryId = row.JournalEntryId,
                    bankStatus = bank?.Status.ToString(), bankAmountRial = bank is null ? null : Text(bank.AmountRial),
                    bankReference = bank?.ExternalReference, bankJournalEntryId = bank?.JournalEntryId,
                    row.UpdatedAtUtc });
            }
            return Results.Ok(new { kind = "cancellation", page = current, hasMore = rows.Count > size, items });
        }

        var normal = await db.NormalSettlements.AsNoTracking().OrderByDescending(x => x.UpdatedAtUtc)
            .ThenBy(x => x.Id).Skip((current - 1) * size).Take(size + 1).ToListAsync(ct);
        return Results.Ok(new { kind = "normal", page = current, hasMore = normal.Count > size, items = normal.Take(size).Select(row => new
        {
            row.Id, row.ContractId, row.TenantUserId, row.BankId,
            bankAmountRial = Text(row.BankPrincipalAmountRial), bankStatus = row.BankPrincipalStatus.ToString(),
            bankReference = row.BankExternalReference, bankJournalEntryId = row.BankJournalEntryId,
            tenantAmountRial = Text(row.TenantResidualAmountRial), tenantStatus = row.TenantResidualStatus.ToString(),
            tenantReference = row.TenantExternalReference, tenantJournalEntryId = row.TenantJournalEntryId,
            row.UpdatedAtUtc, row.CompletedAtUtc
        }) });
    }

    private static string Text(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);
}
