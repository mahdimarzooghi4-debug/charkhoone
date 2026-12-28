using System.Globalization;
using System.Text.Json;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class AdminRevenueEndpoints
{
    internal static void Map(RouteGroupBuilder settings){settings.MapGet("/revenue",ReadAsync);settings.MapGet("/revenue/export",ExportAsync);}

    private static async Task<IResult> ReadAsync(CharkhooneDbContext db,int? page,string? source,CancellationToken ct)
    {
        var number=page??1;
        if(number is <1 or >10000)return Results.BadRequest();
        // Only explicitly classified revenue accounts are eligible; never infer revenue from a payment or principal.
        const string membership="platform-revenue-membership";
        const string owner="platform-revenue-owner-fee";
        const string bank="platform-revenue-bank-fee";
        const string brokerage="platform-revenue-brokerage-share";
        string[] sourceCodes=[membership,owner,bank,brokerage];
        if(!string.IsNullOrEmpty(source)&&!sourceCodes.Contains(source))return Results.BadRequest();
        var accounts=db.LedgerAccounts.AsNoTracking().Where(a=>a.Currency=="IRR"&&sourceCodes.Contains(a.Code));
        var entries=from line in db.JournalLines.AsNoTracking()
                    join a in accounts on line.LedgerAccountId equals a.Id
                    join journal in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals journal.Id
                    select new {line.Id,a.Code,a.ContractId,journal.ReferenceType,journal.ReferenceId,JournalId=journal.Id,
                        journal.OccurredAtUtc,journal.ReversalOfJournalEntryId,journal.Description,line.CreditRial,line.DebitRial};
        var existingCodes=await accounts.Select(x=>x.Code).ToListAsync(ct);
        var totals=await entries.GroupBy(x=>x.Code).Select(g=>new {Code=g.Key,Net=g.Sum(x=>x.CreditRial-x.DebitRial)}).ToListAsync(ct);
        var filtered=string.IsNullOrEmpty(source)?entries:entries.Where(x=>x.Code==source);
        var rows=await filtered.OrderByDescending(x=>x.OccurredAtUtc).ThenBy(x=>x.Id).Skip((number-1)*25).Take(26).ToListAsync(ct);
        string Format(decimal amount)=>amount.ToString(CultureInfo.InvariantCulture);
        return Results.Ok(new {page=number,source,hasMore=rows.Count>25,classifiedAccountsExist=existingCodes.Count>0,
            allSourcesConfigured=sourceCodes.All(existingCodes.Contains),
            sources=sourceCodes.Select(code=>new {code,configured=existingCodes.Contains(code),
                netRial=existingCodes.Contains(code)?Format(totals.Where(x=>x.Code==code).Sum(x=>x.Net)):null}),
            membershipRial=Format(totals.Where(x=>x.Code==membership).Sum(x=>x.Net)),
            ownerFeeRial=Format(totals.Where(x=>x.Code==owner).Sum(x=>x.Net)),
            bankFeeRial=Format(totals.Where(x=>x.Code==bank).Sum(x=>x.Net)),
            brokerageShareRial=Format(totals.Where(x=>x.Code==brokerage).Sum(x=>x.Net)),
            totalRial=Format(totals.Sum(x=>x.Net)),items=rows.Take(25).Select(x=>new {x.Id,x.Code,x.ContractId,x.ReferenceType,x.ReferenceId,x.JournalId,
                x.OccurredAtUtc,x.ReversalOfJournalEntryId,detail=ReadDetail(x.ReferenceType,x.Description),amountRial=Format(x.CreditRial-x.DebitRial)})});
    }


    private static async Task<IResult> ExportAsync(CharkhooneDbContext db,string? source,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        string[] sourceCodes=["platform-revenue-membership","platform-revenue-owner-fee","platform-revenue-bank-fee","platform-revenue-brokerage-share"];
        if(!string.IsNullOrEmpty(source)&&!sourceCodes.Contains(source))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var accounts=db.LedgerAccounts.AsNoTracking().Where(a=>a.Currency=="IRR"&&sourceCodes.Contains(a.Code));
        if(!await accounts.AnyAsync(ct))return Results.NotFound();
        var entries=from line in db.JournalLines.AsNoTracking()
                    join a in accounts on line.LedgerAccountId equals a.Id
                    join journal in db.JournalEntries.AsNoTracking() on line.JournalEntryId equals journal.Id
                    where string.IsNullOrEmpty(source)||a.Code==source
                    orderby journal.OccurredAtUtc descending,line.Id
                    select new {a.Code,JournalId=journal.Id,journal.ReferenceType,journal.OccurredAtUtc,journal.ReversalOfJournalEntryId,line.CreditRial,line.DebitRial};
        var rows=await entries.Take(10001).ToListAsync(ct);
        if(rows.Count>10000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{scopeId="admin",report="admin-revenue",rows=rows.Select(r=>new[]{
            r.Code,"••••"+r.JournalId.ToString("N")[^8..],r.ReferenceType,(r.CreditRial-r.DebitRial).ToString(CultureInfo.InvariantCulture),
            r.OccurredAtUtc.ToString("O"),r.ReversalOfJournalEntryId is not null?"reversed":"recorded"})});
    }

    private static string? ReadDetail(string referenceType,string description)
    {
        string? field=referenceType switch
        {
            "PartnerRevenueReceipt" or "BankInterestRetention"=>"ContractReference",
            "MembershipRevenueReceipt"=>"Name",
            "OwnerRevenueReceipt"=>"ContractId",
            "RevenueReceiptReversal"=>"OriginalDetail",
            _=>null
        };
        if(field is null)return null;
        try
        {
            using var json=JsonDocument.Parse(description);
            if(json.RootElement.ValueKind==JsonValueKind.Object&&json.RootElement.TryGetProperty(field,out var value)&&value.ValueKind==JsonValueKind.String)
                return value.GetString();
        }
        catch(JsonException){}
        return null;
    }
}
