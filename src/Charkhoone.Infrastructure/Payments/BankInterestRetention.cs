using System.Text.Json;
using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Only the trusted execution store calls this helper. The route authority must
// already reserve the gross interest liability and verify the actual accounts.
// No principal account or manual receipt is created or repurposed here.
internal static class BankInterestRetention
{
    internal const string ReferenceType="BankInterestRetention";
    internal const string RevenueCode="platform-revenue-bank-fee";
    internal static string PayableCode(Guid contract)=>$"contract:{contract:D}:bank-interest-payable";
    private static string Key(Guid id)=>ApprovedPaymentRouting.IdempotencyKey(id)+":retained-interest";
    public sealed class RequestMonth { public int ContractMonthNumber{get;set;} public Guid PayeePartyId{get;set;} public decimal AmountRial{get;set;} }

    internal static Task<bool> IsBoundAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)=>
        i.Purpose==ApprovedPaymentPurpose.BankRemittance&&i.ContractId is Guid c?BankInterestRevenueQuote.HasBindingAsync(db,c,ct):Task.FromResult(false);

    internal static async Task<BankInterestRevenueQuote.Quote?> QuoteAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        if(i.Purpose!=ApprovedPaymentPurpose.BankRemittance||i.ContractId is not Guid c)return null;
        var r=await db.Database.SqlQuery<RequestMonth>($"""
            SELECT "ContractMonthNumber","PayeePartyId","AmountRial" FROM public.structured_monthly_payout_requests
            WHERE "Id"={i.InstructionId} AND "ContractId"={c} AND "Purpose"='BankRemittance'
            """).SingleOrDefaultAsync(ct);
        if(r is null||r.AmountRial!=i.AmountRial||r.PayeePartyId!=i.Destination.PartyId)return null;
        var q=await BankInterestRevenueQuote.ReadForContractAsync(db,c,r.ContractMonthNumber,ct);
        return q is not null&&q.BankPartnerId==r.PayeePartyId&&q.NetBankInterestRial==i.AmountRial&&i.AmountRial>0?q:null;
    }

    private static Task<LedgerAccountRow?> PayableAsync(CharkhooneDbContext db,Guid c,CancellationToken ct)=>
        db.LedgerAccounts.FromSqlInterpolated($"""
          SELECT * FROM public.ledger_accounts WHERE "Code"={PayableCode(c)} AND "ContractId"={c} AND "Currency"='IRR' FOR UPDATE
          """).AsNoTracking().SingleOrDefaultAsync(ct);

    private static async Task<decimal> BalanceAsync(CharkhooneDbContext db,Guid account,CancellationToken ct)=>
        await db.JournalLines.AsNoTracking().Where(x=>x.LedgerAccountId==account)
          .SumAsync(x=>x.CreditRial-x.DebitRial,ct);

    internal static async Task<bool> CanClaimAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        if(await QuoteAsync(db,i,ct) is not {} q||await PayableAsync(db,q.ContractId,ct) is not {} payable)return false;
        return await BalanceAsync(db,payable.Id,ct)>=q.GrossInterestRial;
    }

    // Verify the exact liability debit in the confirmed net journal; a generic
    // balanced or principal journal is insufficient. The matching credit must
    // be the contract's interest settlement cash ledger, distinct from principal.
    private static async Task<LedgerAccountRow?> NetJournalPayableAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,Guid journal,CancellationToken ct)
    {
        if(i.ContractId is not Guid c||await PayableAsync(db,c,ct) is not {} payable)return null;
        var lines=await (from l in db.JournalLines.AsNoTracking() join a in db.LedgerAccounts.AsNoTracking() on l.LedgerAccountId equals a.Id
                         where l.JournalEntryId==journal select new{Line=l,Account=a}).ToListAsync(ct);
        var cashCode=$"contract:{c:D}:bank-interest-settlement-cash";
        return lines.Count==2&&lines.Any(x=>x.Account.Id==payable.Id&&x.Line.DebitRial==i.AmountRial&&x.Line.CreditRial==0)&&
          lines.Any(x=>x.Account.Code==cashCode&&x.Account.ContractId==c&&x.Account.Currency=="IRR"&&x.Line.DebitRial==0&&x.Line.CreditRial==i.AmountRial)?payable:null;
    }

    internal static async Task<bool> PostAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,Guid netJournal,DateTimeOffset now,CancellationToken ct)
    {
        if(!await IsBoundAsync(db,i,ct))return true;
        if(db.Database.CurrentTransaction is null||await QuoteAsync(db,i,ct) is not {} q||
           await NetJournalPayableAsync(db,i,netJournal,ct) is not {} payable)return false;
        if(q.CharKhooneShareRial==0)return true;
        if(await BalanceAsync(db,payable.Id,ct)<q.CharKhooneShareRial)return false;
        // Exact reference and idempotency key reject preexisting unrelated
        // revenue. Replays use the already finalized execution proof instead.
        var id=Guid.NewGuid();
        var snapshot=JsonSerializer.Serialize(new{q.AgreementId,q.ContractReference,q.ContractId,q.Month,q.RatePercent,q.GrossInterestRial,q.CharKhooneShareRial,q.NetBankInterestRial,NetJournalId=netJournal});
        if(await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO public.journal_entries ("Id","ReferenceType","ReferenceId","IdempotencyKey","Description","OccurredAtUtc","PostedAtUtc")
          VALUES({id},{ReferenceType},{i.InstructionId},{Key(i.InstructionId)},{snapshot},{now},{now}) ON CONFLICT DO NOTHING
          """,ct)!=1)return false;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO public.ledger_accounts ("Id","Code","Name","Currency","CreatedAtUtc")
          VALUES({Guid.NewGuid()},{RevenueCode},'Bank contractual fee revenue','IRR',{now}) ON CONFLICT ("Code") DO NOTHING
          """,ct);
        var revenue=await db.LedgerAccounts.AsNoTracking().SingleOrDefaultAsync(x=>x.Code==RevenueCode&&x.ContractId==null&&x.Currency=="IRR",ct);
        if(revenue is null)return false;
        db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=id,LedgerAccountId=payable.Id,DebitRial=q.CharKhooneShareRial},
          new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=id,LedgerAccountId=revenue.Id,CreditRial=q.CharKhooneShareRial});
        await db.SaveChangesAsync(ct);
        return true;
    }

    internal static async Task<bool> MatchesTerminalAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,Guid netJournal,CancellationToken ct)
    {
        if(!await IsBoundAsync(db,i,ct))return true;
        if(await QuoteAsync(db,i,ct) is not {} q||await NetJournalPayableAsync(db,i,netJournal,ct) is not {} payable)return false;
        if(q.CharKhooneShareRial==0)return true;
        var j=await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(x=>x.ReferenceType==ReferenceType&&x.ReferenceId==i.InstructionId&&x.IdempotencyKey==Key(i.InstructionId)&&x.ReversalOfJournalEntryId==null,ct);
        if(j is null||await db.JournalEntries.AsNoTracking().AnyAsync(x=>x.ReversalOfJournalEntryId==j.Id,ct))return false;
        var lines=await (from l in db.JournalLines.AsNoTracking() join a in db.LedgerAccounts.AsNoTracking() on l.LedgerAccountId equals a.Id
                         where l.JournalEntryId==j.Id select new{Line=l,Account=a}).ToListAsync(ct);
        return lines.Count==2&&lines.Any(x=>x.Account.Id==payable.Id&&x.Line.DebitRial==q.CharKhooneShareRial&&x.Line.CreditRial==0)&&
          lines.Any(x=>x.Account.Code==RevenueCode&&x.Account.ContractId==null&&x.Account.Currency=="IRR"&&x.Line.DebitRial==0&&x.Line.CreditRial==q.CharKhooneShareRial);
    }
}
