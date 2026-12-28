using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Platform finance administrator only. No account selection, financial amount,
// approval, payment, posting, or provider call accepted from this endpoint.
internal static class StructuredMonthlyPayoutEndpoints
{
    internal static void MapStructuredMonthlyPayoutEndpoints(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/admin/contracts/{contractId:guid}/structured-payouts")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);
        group.MapGet("",ReadAsync);
        group.MapPost("/{month:int}/{purpose}/request",RequestAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private static bool Enabled(IConfiguration c)=>c.GetValue<bool>("StructuredMonthlyPayouts:ReadEnabled");
    private static async Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!PlatformAdminRole.IsAssigned(p)||p.FindAll("sub").Count()!=1||
          p.FindFirstValue("sub") is not {Length:>0 and <=256} subject)return null;
        return await users.FindInternalUserIdAsync(subject,ct);
    }
    public sealed class PayoutRow
    {
        public Guid ContractId{get;set;}public string ContractStatus{get;set;}="";
        public int ContractMonthNumber{get;set;}public DateTimeOffset DueAtUtc{get;set;}
        public string Purpose{get;set;}="";public Guid PayeePartyId{get;set;}public decimal AmountRial{get;set;}
        public Guid? RequestId{get;set;}public decimal? PaidRial{get;set;}public DateTimeOffset? ConfirmedAtUtc{get;set;}
    }
    private static Task<List<PayoutRow>> Rows(CharkhooneDbContext db,Guid contract,CancellationToken ct)=>
        db.Database.SqlQuery<PayoutRow>($"""
          SELECT "ContractId","ContractStatus","ContractMonthNumber","DueAtUtc","Purpose","PayeePartyId","AmountRial","RequestId","PaidRial","ConfirmedAtUtc"
          FROM public.structured_monthly_payout_read WHERE "ContractId"={contract} ORDER BY "ContractMonthNumber","Purpose"
          """).ToListAsync(ct);
    private static bool Complete(List<PayoutRow> rows)=>rows.Count==24&&rows.GroupBy(x=>x.Purpose).Count()==2&&
        rows.GroupBy(x=>x.Purpose).All(g=>g.Select(x=>x.ContractMonthNumber).SequenceEqual(Enumerable.Range(1,12)))&&
        rows.All(x=>x.ContractId==rows[0].ContractId&&x.ContractStatus==rows[0].ContractStatus&&x.PayeePartyId!=Guid.Empty&&
            x.Purpose is "OwnerPayout" or "BankRemittance"&&x.AmountRial>=0&&(x.PaidRial is null||x.PaidRial==x.AmountRial)&&
            (x.PaidRial is null)==(x.ConfirmedAtUtc is null));
    private static bool CanRequest(PayoutRow r,DateTimeOffset now)=>r.ContractStatus=="Active"&&r.AmountRial>0&&
        r.DueAtUtc<=now&&r.RequestId is null&&r.PaidRial is null;
    private static string Money(decimal v)=>v.ToString("0",CultureInfo.InvariantCulture);
    private static Guid RequestId(Guid contract,int month,string purpose)=>Guid.ParseExact(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"ck-structured-monthly-payout-v1:{contract:D}:{month.ToString(CultureInfo.InvariantCulture)}:{purpose}")).AsSpan(0,16)),"N");
    private static async Task<IResult> ReadAsync(Guid contractId,ClaimsPrincipal principal,IUserIdentityLookup users,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is null)return Results.Forbid();
        if(contractId==Guid.Empty)return Results.BadRequest();
        var rows=await Rows(db,contractId,ct);if(!Complete(rows))return Results.NotFound();
        var now=clock.GetUtcNow();
        bool bound=await BankInterestRevenueQuote.HasBindingAsync(db,contractId,ct);
        var items=new List<object>();
        foreach(var x in rows)
        {
            var binding=bound&&x.Purpose=="BankRemittance";
            var quote=binding?await BankInterestRevenueQuote.ReadForContractAsync(db,contractId,x.ContractMonthNumber,ct):null;
            if(quote is not null&&(quote.NetBankInterestRial!=x.AmountRial||quote.BankPartnerId!=x.PayeePartyId))quote=null;
            var pendingShare=binding&&(quote is null||!config.GetValue<bool>("StructuredMonthlyPayouts:NetBankInterestRequestsEnabled")||x.AmountRial==0);
            items.Add(new{x.ContractMonthNumber,x.DueAtUtc,x.Purpose,amountRial=Money(x.AmountRial),x.RequestId,paidRial=Money(x.PaidRial??0),x.ConfirmedAtUtc,
              canRequest=!pendingShare&&CanRequest(x,now),bankSharePending=pendingShare,
              bankShare=quote is null?null:new{agreementReference=quote.ContractReference,ratePercent=quote.RatePercent.ToString("0.####",CultureInfo.InvariantCulture),grossRial=Money(quote.GrossInterestRial),shareRial=Money(quote.CharKhooneShareRial),netRial=Money(quote.NetBankInterestRial)}});
        }
        return Results.Ok(new{scopeId=contractId,items});
    }
    private static async Task<IResult> RequestAsync(Guid contractId,int month,string purpose,HttpRequest request,ClaimsPrincipal principal,
        IUserIdentityLookup users,HttpContext http,IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(contractId==Guid.Empty||month is <1 or >12||purpose is not ("OwnerPayout" or "BankRemittance")||
           request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var locked=await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM public.lease_contracts WHERE "Id"={contractId} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if(locked==Guid.Empty)return Results.NotFound();
        var rows=await Rows(db,contractId,ct);if(!Complete(rows))return Results.NotFound();
        var row=rows.Single(x=>x.ContractMonthNumber==month&&x.Purpose==purpose);
        var id=RequestId(contractId,month,purpose);var now=clock.GetUtcNow();
        if(row.RequestId is {} existing)return existing==id?Results.Ok(new{id}):Results.Conflict();
        if(row.Purpose=="BankRemittance"&&await BankInterestRevenueQuote.HasBindingAsync(db,contractId,ct))
        {
            var quote=await BankInterestRevenueQuote.ReadForContractAsync(db,contractId,month,ct);
            if(!config.GetValue<bool>("StructuredMonthlyPayouts:NetBankInterestRequestsEnabled")||quote is null||
                quote.BankPartnerId!=row.PayeePartyId||quote.NetBankInterestRial!=row.AmountRial||row.AmountRial<=0)
                return Results.Conflict(new{code="bank_interest_net_payment_unavailable"});
        }
        if(!CanRequest(row,now))return Results.Conflict(new{code="structured_payout_unavailable"});
        var affected=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.structured_monthly_payout_requests("Id","ContractId","ContractMonthNumber","Purpose","PayeePartyId","AmountRial","RequestedBy","RequestedAtUtc")
            VALUES({id},{contractId},{month},{purpose},{row.PayeePartyId},{row.AmountRial},{actor},{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(affected!=1)return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="StructuredMonthlyPayoutRequest",AggregateId=id,
            ActorId=$"user:{actor:D}",Action="structured_monthly_payout_requested",
            Reason="Exact contractual payout request only; separate approved funding and provider authority required.",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.Ok(new{id});
    }
}
