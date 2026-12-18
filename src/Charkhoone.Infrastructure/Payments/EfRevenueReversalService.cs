using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Records a confirmed full reversal only; never initiates a refund or infers one
// from cancellation. Partial refunds and refund eligibility require separate policy.
public sealed class EfRevenueReversalService(CharkhooneDbContext db)
{
    public const string RefundOperation="platform_revenue_full_refund";
    public const string RefundAggregate="PlatformRevenueJournal";
    public const string ReversalReference="RevenueReceiptReversal";
    private const string ClearingCode="platform-revenue-receipts-clearing";

    public async Task<PartnerRevenuePostingResult> ReverseAsync(Guid originalJournalId,Guid refundTransactionId,
        DateTimeOffset now,CancellationToken ct=default)
    {
        static PartnerRevenuePostingResult Invalid()=>new(PartnerRevenuePostingOutcome.InvalidEvidence);
        static PartnerRevenuePostingResult Conflict()=>new(PartnerRevenuePostingOutcome.Conflict);
        if(originalJournalId==Guid.Empty||refundTransactionId==Guid.Empty)return Invalid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var refund=await db.ExternalTransactions.FromSqlInterpolated(
            $"SELECT * FROM external_transactions WHERE \"Id\"={refundTransactionId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if(refund is null||refund.Status!=ExternalTransactionStatus.Succeeded||
            refund.OperationType!=RefundOperation||refund.AggregateType!=RefundAggregate||
            refund.AggregateId!=originalJournalId||refund.Currency!="IRR"||
            string.IsNullOrWhiteSpace(refund.Provider)||string.IsNullOrWhiteSpace(refund.ExternalReference)||
            refund.UpdatedAtUtc>now)return Invalid();

        var original=await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==originalJournalId,ct);
        if(original is null||original.ReversalOfJournalEntryId is not null||refund.UpdatedAtUtc<original.OccurredAtUtc||
            original.PostedAtUtc>now)return Invalid();
        if(original.ReferenceType=="MembershipRevenueReceipt")await EfMembershipUsageService.LockPurchaseAsync(db,original.ReferenceId,ct);
        var rows=await (from line in db.JournalLines.AsNoTracking()
            join account in db.LedgerAccounts.AsNoTracking() on line.LedgerAccountId equals account.Id
            where line.JournalEntryId==original.Id
            select new {line.LedgerAccountId,line.DebitRial,line.CreditRial,account.Code,account.Currency,account.ContractId}).ToListAsync(ct);
        if(rows.Count!=2||rows.Any(r=>r.Currency!="IRR"||r.ContractId!=null))return Invalid();
        var clearing=rows.FirstOrDefault(r=>r.Code==ClearingCode);
        var revenue=rows.FirstOrDefault(r=>r.Code!=ClearingCode);
        if(clearing is null||revenue is null)return Invalid();
        bool correctSource=original.ReferenceType switch
        {
            "MembershipRevenueReceipt"=>revenue.Code=="platform-revenue-membership",
            "OwnerRevenueReceipt"=>revenue.Code=="platform-revenue-owner-fee",
            "PartnerRevenueReceipt"=>revenue.Code is "platform-revenue-bank-fee" or "platform-revenue-brokerage-share",
            _=>false
        };
        var amount=revenue.CreditRial;
        if(!correctSource||amount<=0||decimal.Truncate(amount)!=amount||revenue.DebitRial!=0||
            clearing.CreditRial!=0||clearing.DebitRial!=amount||refund.AmountRial!=amount)return Invalid();

        var fingerprint=JsonSerializer.Serialize(new {refund.Provider,refund.ExternalReference,refund.OperationType});
        var key="platform-revenue-refund:"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        var snapshot=JsonSerializer.Serialize(new {OriginalJournalId=original.Id,RefundTransactionId=refund.Id,
            OriginalReferenceType=original.ReferenceType,OriginalReferenceId=original.ReferenceId,
            OriginalDetail=ReadOriginalDetail(original),AmountRial=amount,refund.Provider,refund.ExternalReference});
        var existing=await db.JournalEntries.AsNoTracking().Where(x=>x.ReversalOfJournalEntryId==original.Id).ToListAsync(ct);
        if(existing.Count>0)
        {
            var match=existing.Count==1?existing[0]:null;
            return match is not null&&match.ReferenceType==ReversalReference&&match.ReferenceId==refund.Id&&
                match.IdempotencyKey==key&&match.Description==snapshot
                ?new(PartnerRevenuePostingOutcome.Existing,match.Id):Conflict();
        }

        var journalId=Guid.NewGuid();
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO journal_entries ("Id","ReferenceType","ReferenceId","IdempotencyKey","Description","OccurredAtUtc","PostedAtUtc","ReversalOfJournalEntryId")
            VALUES ({journalId},{ReversalReference},{refund.Id},{key},{snapshot},{refund.UpdatedAtUtc},{now},{original.Id})
            ON CONFLICT DO NOTHING
            """,ct);
        if(inserted!=1)return Conflict();
        var draft=JournalEntryDraft.Create(rows.Select(r=>JournalLineDraft.Create(r.LedgerAccountId,r.CreditRial,r.DebitRial)));
        foreach(var line in draft.Lines)
            db.JournalLines.Add(new JournalLineRow {Id=Guid.NewGuid(),JournalEntryId=journalId,LedgerAccountId=line.LedgerAccountId,
                DebitRial=line.Debit.Rial,CreditRial=line.Credit.Rial});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(PartnerRevenuePostingOutcome.Posted,journalId);
    }

    private static string? ReadOriginalDetail(JournalEntryRow original)
    {
        var field=original.ReferenceType switch
        {
            "MembershipRevenueReceipt"=>"Name","OwnerRevenueReceipt"=>"ContractId","PartnerRevenueReceipt"=>"ContractReference",_=>null
        };
        if(field is null)return null;
        try
        {
            using var json=JsonDocument.Parse(original.Description);
            if(json.RootElement.ValueKind==JsonValueKind.Object&&json.RootElement.TryGetProperty(field,out var value)&&value.ValueKind==JsonValueKind.String)
                return value.GetString();
        }
        catch(JsonException){}
        return null;
    }
}
