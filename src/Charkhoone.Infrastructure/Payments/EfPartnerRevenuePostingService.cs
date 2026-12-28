using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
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

        var expected = bank
            ? BankPlanFinancialPolicy.SplitBankInterest(evidence.EligibleAmountRial, agreement.RatePercent).CharKhooneShareRial
            : RialAmountPolicy.FloorToWholeRial(evidence.EligibleAmountRial * agreement.RatePercent / 100m);
        if (expected <= 0m || receipt.AmountRial != expected) return Invalid();
        var code = bank ? "platform-revenue-bank-fee" : "platform-revenue-brokerage-share";
        var snapshot = JsonSerializer.Serialize(new { evidence.AgreementId, evidence.PartnerId,
            agreement.ContractReference, agreement.RatePercent, evidence.EligiblePaymentDate,
            evidence.EligibleAmountRial, FeeRial = expected, receipt.Provider, receipt.ExternalReference, receipt.OperationType });

        return await PlatformRevenueJournal.PostAsync(db,receipt,JournalReference,receipt.Id,code,
            bank ? "Bank contractual fee revenue" : "Brokerage contractual share revenue",snapshot,expected,postedAtUtc,tx,ct);
    }
}
