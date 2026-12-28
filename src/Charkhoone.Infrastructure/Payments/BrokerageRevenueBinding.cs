using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

internal static class BrokerageRevenueBinding
{
    public sealed class Request{public Guid BrokerageId{get;set;}public Guid AgreementId{get;set;}public decimal AmountRial{get;set;}}
    internal static async Task<bool> MatchesAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        var row=await db.Database.SqlQuery<Request>($"""
            SELECT "BrokerageId","AgreementId","AmountRial" FROM public.brokerage_platform_revenue_requests WHERE "Id"={i.InstructionId}
            """).SingleOrDefaultAsync(ct);
        if(i.Purpose!=ApprovedPaymentPurpose.BrokeragePlatformRevenue)return row is null;
        return row is not null&&i.ContractId is null&&row.BrokerageId==i.Source.PartyId&&row.AmountRial==i.AmountRial&&i.ApprovalId!=row.AgreementId&&i.ApprovalId!=i.InstructionId&&ApprovedPaymentRouting.IsValid(i);
    }
    internal static async Task<bool> JournalMatchesAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,Guid journal,CancellationToken ct)
    {
        if(i.Purpose!=ApprovedPaymentPurpose.BrokeragePlatformRevenue)return true;
        var lines=await(from l in db.JournalLines.AsNoTracking() join a in db.LedgerAccounts.AsNoTracking() on l.LedgerAccountId equals a.Id
                        where l.JournalEntryId==journal select new{Line=l,Account=a}).ToListAsync(ct);
        // Provider-confirmed cash-side account mapping is the trusted finalizer's
        // responsibility. Require the exact existing platform revenue class.
        return lines.Count==2&&lines.Any(x=>x.Account.Code=="platform-revenue-brokerage-share"&&x.Account.ContractId==null&&x.Account.Currency=="IRR"&&x.Line.CreditRial==i.AmountRial&&x.Line.DebitRial==0)&&
          lines.Any(x=>x.Account.Code=="platform-revenue-receipts-clearing"&&x.Account.ContractId==null&&x.Account.Currency=="IRR"&&x.Line.DebitRial==i.AmountRial&&x.Line.CreditRial==0);
    }
}
