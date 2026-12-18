using System.Globalization;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class AdminRevenueEndpoints
{
    internal static void Map(RouteGroupBuilder settings)=>settings.MapGet("/revenue",ReadAsync);

    private static async Task<IResult> ReadAsync(CharkhooneDbContext db,int? page,CancellationToken ct)
    {
        var number=page??1;
        if(number is <1 or >10000)return Results.BadRequest();
        // Only explicitly classified revenue accounts are eligible; never infer revenue from a payment or principal.
        const string membership="platform-revenue-membership";
        const string owner="platform-revenue-owner-fee";
        var accounts=db.LedgerAccounts.AsNoTracking().Where(a=>a.Currency=="IRR"&&(a.Code==membership||a.Code==owner));
        var entries=from line in db.JournalLines.AsNoTracking()
                    join a in accounts on line.LedgerAccountId equals a.Id
                    join journal in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals journal.Id
                    select new {line.Id,a.Code,a.ContractId,journal.ReferenceType,journal.ReferenceId,JournalId=journal.Id,
                        journal.OccurredAtUtc,line.CreditRial,line.DebitRial};
        var totals=await entries.GroupBy(x=>x.Code).Select(g=>new {Code=g.Key,Net=g.Sum(x=>x.CreditRial-x.DebitRial)}).ToListAsync(ct);
        var rows=await entries.OrderByDescending(x=>x.OccurredAtUtc).ThenBy(x=>x.Id).Skip((number-1)*25).Take(26).ToListAsync(ct);
        string Format(decimal amount)=>amount.ToString(CultureInfo.InvariantCulture);
        return Results.Ok(new {page=number,hasMore=rows.Count>25,classifiedAccountsExist=await accounts.AnyAsync(ct),
            membershipRial=Format(totals.Where(x=>x.Code==membership).Sum(x=>x.Net)),
            ownerFeeRial=Format(totals.Where(x=>x.Code==owner).Sum(x=>x.Net)),
            totalRial=Format(totals.Sum(x=>x.Net)),items=rows.Take(25).Select(x=>new {x.Id,x.Code,x.ContractId,x.ReferenceType,x.ReferenceId,x.JournalId,
                x.OccurredAtUtc,amountRial=Format(x.CreditRial-x.DebitRial)})});
    }
}
