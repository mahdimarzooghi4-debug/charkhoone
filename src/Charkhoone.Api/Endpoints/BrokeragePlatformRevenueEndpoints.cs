using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// A separately declared contractual platform share, never the gross return of
// invested resources. This action records only a payment request.
internal static class BrokeragePlatformRevenueEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        var g=api.MapGroup("/brokerages/{brokerageId:guid}/platform-revenue").RequireAuthorization();
        g.MapGet("",ReadManager);
        g.MapPost("",Submit).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        api.MapGet("/admin/brokerages/{brokerageId:guid}/platform-revenue",ReadAdmin)
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);
    }
    private static bool Enabled(IConfiguration configuration)=>configuration.GetValue<bool>("BrokeragePlatformRevenue:Enabled")
        &&configuration.GetValue<bool>("BrokeragePortal:Enabled")&&configuration.GetValue<bool>("BrokerageStaff:Enabled");
    private static async Task<Guid?> Manager(Guid b,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,CancellationToken ct)
    {
        if(p.HasClaim("charkhoone_roles","customer")||p.FindAll("sub").Count()!=1||await BrokerageStaffEndpoints.ResolveManagerAsync(p,users,ct) is not {} id)return null;
        var own=await db.Database.SqlQuery<bool>($"""
         SELECT EXISTS(SELECT 1 FROM public.brokerage_partners b JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
           JOIN public.users u ON u."Id"=s."UserId" WHERE b."Id"={b} AND b."IsActive" AND s."UserId"={id} AND s."Role"='manager' AND s."IsActive"
           AND u."OidcSubject"={p.FindFirstValue("sub")!}) AS "Value"
         """).SingleAsync(ct);
        return own&&await BrokerageAgreementGrantEndpoints.IsGranted(db,b,id,ct)?id:null;
    }
    public sealed class Agreement{public Guid Id{get;set;}public string ContractReference{get;set;}="";public decimal RatePercent{get;set;}public DateOnly StartsOn{get;set;}public DateOnly? EndsOn{get;set;}}
    public sealed class Row{public Guid Id{get;set;}public Guid AgreementId{get;set;}public int PersianYear{get;set;}public int PersianMonth{get;set;}public decimal AmountRial{get;set;}public string ContractReference{get;set;}="";public DateTimeOffset? ConfirmedAtUtc{get;set;}}
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Input(Guid Id,Guid AgreementId,int PersianYear,int PersianMonth,string AmountRial,bool Confirm);
    private static async Task<IResult> Read(Guid b,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        var a=await db.Database.SqlQuery<Agreement>($"""
          SELECT "Id","ContractReference","RatePercent","StartsOn","EndsOn" FROM public.partner_revenue_agreements
          WHERE "BrokerageId"={b} AND "BankDirectoryId" IS NULL AND "RatePercent">0 ORDER BY "StartsOn" DESC,"Id" LIMIT 501
          """).ToListAsync(ct);
        if(a.Count>500)return Results.Conflict();
        var rows=await db.Database.SqlQuery<Row>($"""
          SELECT "Id","AgreementId","PersianYear","PersianMonth","AmountRial","ContractReference","ConfirmedAtUtc"
          FROM public.brokerage_platform_revenue_read WHERE "BrokerageId"={b} ORDER BY "PersianYear" DESC,"PersianMonth" DESC,"Id" LIMIT 101
          """).ToListAsync(ct);
        var local=TimeZoneInfo.ConvertTime(clock.GetUtcNow(),TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran"));
        var cal=new PersianCalendar();return Results.Ok(new{brokerageId=b,persianYear=cal.GetYear(local.DateTime),persianMonth=cal.GetMonth(local.DateTime),
            agreements=a.Select(x=>new{x.Id,x.ContractReference,ratePercent=x.RatePercent.ToString("0.####",CultureInfo.InvariantCulture),x.StartsOn,x.EndsOn}),
            hasMore=rows.Count>100,items=rows.Take(100).Select(x=>new{x.Id,x.AgreementId,x.PersianYear,x.PersianMonth,x.ContractReference,amountRial=x.AmountRial.ToString("0",CultureInfo.InvariantCulture),x.ConfirmedAtUtc})});
    }
    private static async Task<IResult> ReadManager(Guid brokerageId,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";if(!Enabled(config))return Results.NotFound();
        if(await Manager(brokerageId,p,users,db,ct) is null)return Results.NotFound();
        return await Read(brokerageId,db,clock,ct);
    }
    private static async Task<IResult> ReadAdmin(Guid brokerageId,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";if(!Enabled(config))return Results.NotFound();
        if(!PlatformAdminRole.IsAssigned(p))return Results.Forbid();
        if(!await db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM public.brokerage_partners WHERE "Id"={brokerageId}) AS "Value" """).SingleAsync(ct))return Results.NotFound();
        return await Read(brokerageId,db,clock,ct);
    }
    private static async Task<IResult> Submit(Guid brokerageId,Input input,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";if(!Enabled(config))return Results.NotFound();
        if(!input.Confirm||input.Id==Guid.Empty||input.AgreementId==Guid.Empty||input.AmountRial is not {Length:>0 and <=16}||
            !input.AmountRial.All(c=>c is >= '0' and <= '9')||!decimal.TryParse(input.AmountRial,NumberStyles.None,CultureInfo.InvariantCulture,out var amount)
            ||amount<=0||amount>1_000_000_000_000_000m||BrokerageMonthlyProfitEndpoints.PeriodEnd(input.PersianYear,input.PersianMonth) is not {} cutoff)return Results.BadRequest();
        var now=clock.GetUtcNow();if(cutoff>now)return Results.Conflict();
        var date=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cutoff.AddTicks(-1),TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM public.brokerage_partners WHERE "Id"={brokerageId} FOR UPDATE""").SingleOrDefaultAsync(ct)==Guid.Empty)return Results.NotFound();
        if(await Manager(brokerageId,p,users,db,ct) is not {} actor)return Results.NotFound();
        if(!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.partner_revenue_agreements a WHERE a."Id"={input.AgreementId} AND a."BrokerageId"={brokerageId}
             AND a."BankDirectoryId" IS NULL AND a."RatePercent">0 AND a."StartsOn"<={date} AND (a."EndsOn" IS NULL OR a."EndsOn">={date})) AS "Value"
            """).SingleAsync(ct))return Results.NotFound();
        var prior=await db.Database.SqlQuery<Row>($"""
            SELECT r."Id",r."AgreementId",r."PersianYear",r."PersianMonth",r."AmountRial",a."ContractReference",NULL::timestamptz AS "ConfirmedAtUtc"
            FROM public.brokerage_platform_revenue_requests r JOIN public.partner_revenue_agreements a ON a."Id"=r."AgreementId"
            WHERE r."AgreementId"={input.AgreementId} AND r."PersianYear"={input.PersianYear} AND r."PersianMonth"={input.PersianMonth} AND r."BrokerageId"={brokerageId}
            """).SingleOrDefaultAsync(ct);
        if(prior is not null)return prior.Id==input.Id&&prior.AmountRial==amount?Results.Ok(new{id=prior.Id}):Results.Conflict();
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.brokerage_platform_revenue_requests ("Id","BrokerageId","AgreementId","PersianYear","PersianMonth","EligibleOn","AmountRial","RequestedBy","RequestedAtUtc")
             VALUES({input.Id},{brokerageId},{input.AgreementId},{input.PersianYear},{input.PersianMonth},{date},{amount},{actor},{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(count!=1)return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokeragePlatformRevenueRequest",AggregateId=input.Id,ActorId=$"user:{actor:D}",
            Action="brokerage_platform_revenue_requested",Reason="Manually declared platform share; no transfer or ledger posting.",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.Ok(new{id=input.Id});
    }
}
