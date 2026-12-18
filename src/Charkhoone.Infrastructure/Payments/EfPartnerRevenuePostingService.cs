using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

public enum PartnerRevenuePostingOutcome { Posted, Existing, InvalidEvidence, Conflict }
public sealed record PartnerRevenueEvidence(Guid ExternalTransactionId, Guid AgreementId, Guid PartnerId,
    DateOnly EligiblePaymentDate, decimal EligibleAmountRial);
public sealed record PartnerRevenuePostingResult(PartnerRevenuePostingOutcome Outcome, Guid? JournalId = null);

// Internal integration boundary only. The caller must be a trusted settlement adapter
// supplying the verified eligible basis/date, never a browser request or guessed principal.
public sealed class EfPartnerRevenuePostingService(CharkhooneDbContext db)
{
    public const string BankReceiptOperation = "platform_bank_fee_receipt";
    public const string BrokerageReceiptOperation = "platform_brokerage_share_receipt";
    public const string EvidenceAggregate = "PartnerRevenueAgreement";
    private const string JournalReference = "PartnerRevenueReceipt";
    private const string ClearingCode = "platform-revenue-receipts-clearing";

    public sealed class Agreement
    {
        public Guid? BankDirectoryId { get; set; }
        public Guid? BrokerageId { get; set; }
        public decimal RatePercent { get; set; }
        public DateOnly StartsOn { get; set; }
        public DateOnly? EndsOn { get; set; }
        public string ContractReference { get; set; } = "";
    }

    public async Task<PartnerRevenuePostingResult> PostAsync(PartnerRevenueEvidence evidence,
        DateTimeOffset postedAtUtc, CancellationToken ct = default)
    {
        static PartnerRevenuePostingResult Invalid() => new(PartnerRevenuePostingOutcome.InvalidEvidence);
        static PartnerRevenuePostingResult Conflict() => new(PartnerRevenuePostingOutcome.Conflict);
        if (evidence.ExternalTransactionId == Guid.Empty || evidence.AgreementId == Guid.Empty ||
            evidence.PartnerId == Guid.Empty || evidence.EligiblePaymentDate == default ||
            evidence.EligibleAmountRial <= 0m || evidence.EligibleAmountRial > 1000000000000000m ||
            decimal.Truncate(evidence.EligibleAmountRial) != evidence.EligibleAmountRial) return Invalid();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = await db.ExternalTransactions.FromSqlInterpolated(
            $"SELECT * FROM external_transactions WHERE \"Id\"={evidence.ExternalTransactionId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (receipt is null || receipt.Status != ExternalTransactionStatus.Succeeded ||
            receipt.AggregateType != EvidenceAggregate || receipt.AggregateId != evidence.AgreementId ||
            receipt.Currency != "IRR" || string.IsNullOrWhiteSpace(receipt.Provider) ||
            string.IsNullOrWhiteSpace(receipt.ExternalReference) || receipt.UpdatedAtUtc > postedAtUtc ||
            receipt.OperationType is not (BankReceiptOperation or BrokerageReceiptOperation)) return Invalid();

        var agreement = await db.Database.SqlQuery<Agreement>($"""
            SELECT "BankDirectoryId","BrokerageId","RatePercent","StartsOn","EndsOn","ContractReference"
            FROM partner_revenue_agreements WHERE "Id"={evidence.AgreementId}
            """).SingleOrDefaultAsync(ct);
        bool bank = receipt.OperationType == BankReceiptOperation;
        if (agreement is null || (bank ? agreement.BankDirectoryId : agreement.BrokerageId) != evidence.PartnerId ||
            evidence.EligiblePaymentDate < agreement.StartsOn ||
            (agreement.EndsOn is DateOnly end && evidence.EligiblePaymentDate > end)) return Invalid();

        var expected = RialAmountPolicy.FloorToWholeRial(evidence.EligibleAmountRial * agreement.RatePercent / 100m);
        if (expected <= 0m || receipt.AmountRial != expected) return Invalid();
        var code = bank ? "platform-revenue-bank-fee" : "platform-revenue-brokerage-share";
        var snapshot = JsonSerializer.Serialize(new { evidence.AgreementId, evidence.PartnerId,
            agreement.ContractReference, agreement.RatePercent, evidence.EligiblePaymentDate,
            evidence.EligibleAmountRial, FeeRial = expected, receipt.Provider, receipt.ExternalReference, receipt.OperationType });

        // A receipt cannot be booked twice even if a provider confirmation is replayed with
        // a different local transaction ID. Preserve the exact historic snapshot on retry.
        var fingerprint = JsonSerializer.Serialize(new {receipt.Provider, receipt.ExternalReference, receipt.OperationType});
        var key = "partner-revenue:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        var existing = await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(
            x => x.ReferenceType == JournalReference && x.ReferenceId == receipt.Id, ct);
        if (existing is not null)
            return existing.IdempotencyKey == key && existing.Description == snapshot
                ? new(PartnerRevenuePostingOutcome.Existing, existing.Id) : Conflict();

        var journalId = Guid.NewGuid();
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO journal_entries ("Id","ReferenceType","ReferenceId","IdempotencyKey","Description","OccurredAtUtc","PostedAtUtc")
            VALUES ({journalId},{JournalReference},{receipt.Id},{key},{snapshot},{receipt.UpdatedAtUtc},{postedAtUtc})
            ON CONFLICT ("IdempotencyKey") DO NOTHING
            """,ct);
        if (inserted != 1) return Conflict();

        var debitId = await EnsureAccountAsync(ClearingCode, "Confirmed platform revenue receipts clearing", postedAtUtc, ct);
        var creditId = await EnsureAccountAsync(code, bank ? "Bank contractual fee revenue" : "Brokerage contractual share revenue", postedAtUtc, ct);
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

    private async Task<Guid> EnsureAccountAsync(string code,string name,DateTimeOffset now,CancellationToken ct)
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
