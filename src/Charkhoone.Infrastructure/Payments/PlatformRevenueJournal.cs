using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Charkhoone.Infrastructure.Payments;

internal static class PlatformRevenueJournal
{
    private const string ClearingCode = "platform-revenue-receipts-clearing";

    internal static async Task<PartnerRevenuePostingResult> PostAsync(CharkhooneDbContext db, ExternalTransactionRow receipt,
        string referenceType,Guid referenceId,string code,string accountName,string snapshot,decimal expected,
        DateTimeOffset postedAtUtc,IDbContextTransaction tx,CancellationToken ct)
    {
        static PartnerRevenuePostingResult Conflict() => new(PartnerRevenuePostingOutcome.Conflict);
        // A receipt cannot be booked twice even if a provider confirmation is replayed with
        // a different local transaction ID. Preserve the exact historic snapshot on retry.
        var fingerprint = JsonSerializer.Serialize(new {receipt.Provider, receipt.ExternalReference, receipt.OperationType});
        var key = "partner-revenue:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        var existing = await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(
            x => x.ReferenceType == referenceType && x.ReferenceId == referenceId, ct);
        if (existing is not null)
            return existing.IdempotencyKey == key && existing.Description == snapshot
                ? new(PartnerRevenuePostingOutcome.Existing, existing.Id) : Conflict();

        var journalId = Guid.NewGuid();
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO journal_entries ("Id","ReferenceType","ReferenceId","IdempotencyKey","Description","OccurredAtUtc","PostedAtUtc")
            VALUES ({journalId},{referenceType},{referenceId},{key},{snapshot},{receipt.UpdatedAtUtc},{postedAtUtc})
            ON CONFLICT DO NOTHING
            """,ct);
        if (inserted != 1) return Conflict();

        var debitId = await EnsureAccountAsync(db,ClearingCode, "Confirmed platform revenue receipts clearing", postedAtUtc, ct);
        var creditId = await EnsureAccountAsync(db,code, accountName, postedAtUtc, ct);
        // Clearing is not a claim that the funds have landed in a particular cash account.
        // Reconciliation of clearing to cash is a separately evidenced workflow.
        var draft = JournalEntryDraft.Create([
            JournalLineDraft.Create(debitId,expected,0m),
            JournalLineDraft.Create(creditId,0m,expected)]);
        foreach (var line in draft.Lines)
            db.JournalLines.Add(new JournalLineRow { Id = Guid.NewGuid(), JournalEntryId = journalId,
                LedgerAccountId = line.LedgerAccountId, DebitRial = line.Debit.Rial, CreditRial = line.Credit.Rial });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(PartnerRevenuePostingOutcome.Posted,journalId);
    }

    private static async Task<Guid> EnsureAccountAsync(CharkhooneDbContext db,string code,string name,DateTimeOffset now,CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ledger_accounts ("Id","Code","Name","Currency","CreatedAtUtc")
            VALUES ({Guid.NewGuid()},{code},{name},'IRR',{now})
            ON CONFLICT ("Code") DO NOTHING
            """,ct);
        return await db.LedgerAccounts.AsNoTracking().Where(a=>a.Code==code && a.Currency=="IRR" && a.ContractId==null)
            .Select(a=>a.Id).SingleAsync(ct);
    }
}
