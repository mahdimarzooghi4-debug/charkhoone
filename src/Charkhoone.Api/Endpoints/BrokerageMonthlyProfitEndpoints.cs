using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Reporting and a durable payment request only. No provider invocation, ledger
// write, external balance claim or authority to debit from these endpoints.
internal static class BrokerageMonthlyProfitEndpoints
{
    private const int PageSize = 25;
    private static bool Enabled(IConfiguration c) => c.GetValue<bool>("BrokerageMonthlyProfit:Enabled");
    private static bool ManagerEnabled(IConfiguration c) => Enabled(c) &&
        c.GetValue<bool>("BrokeragePortal:Enabled") && c.GetValue<bool>("BrokerageStaff:Enabled");
    private static void Private(HttpContext http) => http.Response.Headers.CacheControl = "private, no-store";
    private static IResult Error(int status,string code) => Results.Json(new { code },statusCode:status);

    internal static void Map(RouteGroupBuilder api)
    {
        var manager = api.MapGroup("/brokerages/{brokerageId:guid}").RequireAuthorization();
        manager.MapGet("/resources",ReadResources);
        manager.MapGet("/monthly-profits",ReadReports);
        manager.MapGet("/resources/export",ExportManagerResources).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        manager.MapGet("/monthly-profits/export",ExportManagerReports).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        manager.MapPost("/monthly-profits",SubmitReport).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        manager.MapPost("/monthly-profits/{reportId:guid}/payment-request",RequestPayment).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        var admin = api.MapGroup("/admin/brokerages/{brokerageId:guid}").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);
        admin.MapGet("/resources",ReadAdminResources);
        admin.MapGet("/monthly-profits",ReadAdminReports);
        admin.MapGet("/resources/export",ExportAdminResources).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("/monthly-profits/export",ExportAdminReports).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private sealed record Actor(Guid UserId,string Subject,bool Employee=false);
    private static async Task<Actor?> ResolveActor(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(p.FindAll("sub").Count()!=1||p.FindFirstValue("sub") is not {Length:>0 and <=200} subject||
            await BrokerageStaffEndpoints.ResolveManagerAsync(p,users,ct) is not {} id)return null;
        return new(id,subject);
    }
    private static async Task<Actor?> ResolveAccess(IConfiguration config,CharkhooneDbContext db,Guid b,
        ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct,params string[] capabilities)
    {
        if(await ResolveActor(p,users,ct) is {} manager)return manager;
        if(p.FindAll("sub").Count()!=1||p.FindFirstValue("sub") is not {Length:>0 and <=200} subject)return null;
        foreach(var capability in capabilities)
            if(await BrokerageProfitEmployeeCapabilities.ResolveAsync(config,db,b,p,users,capability,ct) is {} employee)
                return new(employee,subject,true);
        return null;
    }
    public sealed class PartnerRow {public Guid BrokerageId{get;set;}public string Name{get;set;}="";}
    private static Task<PartnerRow?> Partner(CharkhooneDbContext db,Guid b,Actor? actor,CancellationToken ct) =>
        actor is null?db.Database.SqlQuery<PartnerRow>($"""SELECT "Id" AS "BrokerageId","Name" FROM public.brokerage_partners WHERE "Id"={b}""").SingleOrDefaultAsync(ct):
        db.Database.SqlQuery<PartnerRow>($"""
            SELECT b."Id" AS "BrokerageId",b."Name"
            FROM public.brokerage_partners b JOIN public.brokerage_staff s ON s."BrokerageId"=b."Id"
            JOIN public.users u ON u."Id"=s."UserId"
            WHERE b."Id"={b} AND b."IsActive" AND s."UserId"={actor.UserId}
              AND s."IsActive" AND ((NOT {actor.Employee} AND s."Role"='manager') OR ({actor.Employee} AND s."Role" IN ('viewer','operations'))) AND u."OidcSubject"={actor.Subject}
            """).SingleOrDefaultAsync(ct);
    private static async Task<bool> LockPartner(CharkhooneDbContext db,Guid b,CancellationToken ct) =>
        await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM public.brokerage_partners WHERE "Id"={b} FOR UPDATE""").SingleOrDefaultAsync(ct)!=Guid.Empty;

    public sealed class Totals
    {
        public decimal BankInRial{get;set;}public decimal SettlementInRial{get;set;}public decimal RecordedReturnRial{get;set;}
        public long EvidenceCount{get;set;} public string Fingerprint{get;set;}="";
        public decimal Net => BankInRial+SettlementInRial-RecordedReturnRial;
    }
    private static Task<Totals> ResourceTotals(CharkhooneDbContext db,Guid b,DateTimeOffset cutoff,CancellationToken ct)=>
        db.Database.SqlQuery<Totals>($"""
            SELECT COALESCE(sum("AmountRial") FILTER(WHERE "Purpose"='BankFunding'),0) AS "BankInRial",
              COALESCE(sum("AmountRial") FILTER(WHERE "Purpose"='BrokeragePlacement'),0) AS "SettlementInRial",
              COALESCE(sum("AmountRial") FILTER(WHERE "Purpose"='BrokerageReturn'),0) AS "RecordedReturnRial",
              count(*) AS "EvidenceCount",
              encode(sha256(convert_to(COALESCE(string_agg("InstructionId"::text||':'||"Purpose"||':'||trunc("AmountRial")::text||':'||"ContractId"::text,'|' ORDER BY "InstructionId"),''),'UTF8')),'hex') AS "Fingerprint"
            FROM public.brokerage_confirmed_resource_movements WHERE "BrokerageId"={b} AND "ConfirmedAtUtc"<{cutoff}
            """).SingleAsync(ct);

    public sealed class Movement
    {
        public Guid InstructionId{get;set;}public Guid ContractId{get;set;}public Guid CaseId{get;set;}
        public string Purpose{get;set;}="";public string SourceKind{get;set;}="";public string DestinationKind{get;set;}="";
        public decimal AmountRial{get;set;}public DateTimeOffset ConfirmedAtUtc{get;set;}
    }
    public sealed class Report
    {
        public Guid Id{get;set;}public int PersianYear{get;set;}public int PersianMonth{get;set;}public decimal ProfitRial{get;set;}
        public decimal? ReportedRatePercent{get;set;}public DateTimeOffset ReportedAtUtc{get;set;}
        public decimal BankInRial{get;set;}public decimal SettlementInRial{get;set;}public decimal RecordedReturnRial{get;set;}
        public long ResourceEvidenceCount{get;set;}public string ResourceFingerprint{get;set;}="";
        public DateTimeOffset PeriodEndUtc{get;set;}public bool PaymentRequested{get;set;}public decimal PaidRial{get;set;}
    }

    private static string Money(decimal v)=>v.ToString("0",CultureInfo.InvariantCulture);
    private static object ToReport(Report r)=>new
    {
        r.Id,r.PersianYear,r.PersianMonth,profitRial=Money(r.ProfitRial),
        reportedRatePercent=r.ReportedRatePercent?.ToString("0.####",CultureInfo.InvariantCulture),r.ReportedAtUtc,
        principalInRial=Money(r.BankInRial+r.SettlementInRial),principalReturnRial=Money(r.RecordedReturnRial),
        netRecordedRial=Money(r.BankInRial+r.SettlementInRial-r.RecordedReturnRial),r.PaymentRequested,paidRial=Money(r.PaidRial)
    };
    private static IQueryable<Report> Reports(CharkhooneDbContext db,Guid b)=>db.Database.SqlQuery<Report>($"""
        SELECT r."Id",r."PersianYear",r."PersianMonth",r."ProfitRial",r."ReportedRatePercent",r."ReportedAtUtc",
               r."BankInRial",r."SettlementInRial",r."RecordedReturnRial",r."ResourceEvidenceCount",r."ResourceFingerprint",r."PeriodEndUtc",
               q."Id" IS NOT NULL AS "PaymentRequested",COALESCE(p."AmountRial",0) AS "PaidRial"
        FROM public.brokerage_monthly_profit_reports r
        LEFT JOIN public.brokerage_monthly_profit_payment_requests q ON q."ReportId"=r."Id" AND q."BrokerageId"=r."BrokerageId"
        LEFT JOIN public.brokerage_confirmed_profit_receipts p ON p."ReportId"=r."Id" AND p."BrokerageId"=r."BrokerageId"
        WHERE r."BrokerageId"={b}
        """);

    private static async Task<IResult> ReadResources(Guid brokerageId,int? page,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!ManagerEnabled(config))return Results.NotFound();
        return await Resources(brokerageId,page,p,users,config,db,clock,ct);
    }
    private static Task<IResult> ReadAdminResources(Guid brokerageId,int? page,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);return Enabled(config)?Resources(brokerageId,page,null,null,config,db,clock,ct):Task.FromResult(Results.NotFound());
    }
    private static async Task<IResult> Resources(Guid b,int? requested,ClaimsPrincipal? p,IUserIdentityLookup? users,IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        var page=requested??1;if(b==Guid.Empty||page is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        Actor? actor=null;if(p is not null&&(actor=await ResolveAccess(config,db,b,p,users!,ct,BrokerageProfitEmployeeCapabilities.ResourcesRead)) is null)return Results.Forbid();
        if(await Partner(db,b,actor,ct) is not {} partner)return Results.NotFound();
        var now=clock.GetUtcNow();
        var totals=await ResourceTotals(db,b,now,ct);
        var rows=await db.Database.SqlQuery<Movement>($"""
            SELECT "InstructionId","ContractId","CaseId","Purpose","SourceKind","DestinationKind","AmountRial","ConfirmedAtUtc"
            FROM public.brokerage_confirmed_resource_movements WHERE "BrokerageId"={b} AND "ConfirmedAtUtc"<{now}
            ORDER BY "ConfirmedAtUtc" DESC,"InstructionId" LIMIT {PageSize+1} OFFSET {(page-1)*PageSize}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{partner.BrokerageId,partner.Name,bankInRial=Money(totals.BankInRial),settlementInRial=Money(totals.SettlementInRial),
            recordedReturnRial=Money(totals.RecordedReturnRial),netRecordedRial=Money(totals.Net),hasConfirmedResources=totals.EvidenceCount>0,
            page,hasMore=rows.Count>PageSize,items=rows.Take(PageSize).Select(x=>new{x.InstructionId,x.ContractId,x.CaseId,x.Purpose,x.SourceKind,x.DestinationKind,
                amountRial=Money(x.AmountRial),x.ConfirmedAtUtc})});
    }
    private static async Task<IResult> ReadReports(Guid brokerageId,int? page,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!ManagerEnabled(config))return Results.NotFound();
        return await ReportList(brokerageId,page,p,users,config,db,ct);
    }
    private static Task<IResult> ReadAdminReports(Guid brokerageId,int? page,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);return Enabled(config)?ReportList(brokerageId,page,null,null,config,db,ct):Task.FromResult(Results.NotFound());
    }
    private static async Task<IResult> ReportList(Guid b,int? requested,ClaimsPrincipal? p,IUserIdentityLookup? users,IConfiguration config,CharkhooneDbContext db,CancellationToken ct)
    {
        var page=requested??1;if(b==Guid.Empty||page is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        Actor? actor=null;if(p is not null&&(actor=await ResolveAccess(config,db,b,p,users!,ct,BrokerageProfitEmployeeCapabilities.ResourcesRead,
            BrokerageProfitEmployeeCapabilities.ProfitsReport,BrokerageProfitEmployeeCapabilities.ProfitsRequest)) is null)return Results.Forbid();
        if(await Partner(db,b,actor,ct) is not {} partner)return Results.NotFound();
        var rows=await Reports(db,b).OrderByDescending(x=>x.PersianYear).ThenByDescending(x=>x.PersianMonth).ThenBy(x=>x.Id)
            .Skip((page-1)*PageSize).Take(PageSize+1).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{partner.BrokerageId,partner.Name,page,hasMore=rows.Count>PageSize,items=rows.Take(PageSize).Select(ToReport)});
    }

    private static async Task<IResult> ExportManagerResources(Guid brokerageId,ClaimsPrincipal p,IUserIdentityLookup users,
        CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!ManagerEnabled(config))return Results.NotFound();
        return await Export(brokerageId,p,users,config,false,db,clock,ct);
    }
    private static async Task<IResult> ExportManagerReports(Guid brokerageId,ClaimsPrincipal p,IUserIdentityLookup users,
        CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!ManagerEnabled(config))return Results.NotFound();
        return await Export(brokerageId,p,users,config,true,db,clock,ct);
    }
    private static Task<IResult> ExportAdminResources(Guid brokerageId,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);return Enabled(config)?Export(brokerageId,null,null,config,false,db,clock,ct):Task.FromResult(Results.NotFound());
    }
    private static Task<IResult> ExportAdminReports(Guid brokerageId,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);return Enabled(config)?Export(brokerageId,null,null,config,true,db,clock,ct):Task.FromResult(Results.NotFound());
    }
    private static async Task<IResult> Export(Guid b,ClaimsPrincipal? p,IUserIdentityLookup? users,IConfiguration config,bool profits,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        if(b==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        // Excel is financial data export, not implicit in a staff read/report grant.
        Actor? actor=null;if(p is not null&&(actor=await ResolveActor(p,users!,ct)) is null)return Results.Forbid();
        if(await Partner(db,b,actor,ct) is null)return Results.NotFound();
        if(profits){
            var rows=await Reports(db,b).OrderByDescending(x=>x.PersianYear).ThenByDescending(x=>x.PersianMonth).ThenBy(x=>x.Id).Take(10001).ToListAsync(ct);
            if(rows.Count>10000)return Results.Conflict();
            await tx.CommitAsync(ct);
            return Results.Ok(new{scopeId=b,report="brokerage-monthly-profits",rows=rows.Select(r=>new[]{
                r.PersianYear.ToString(CultureInfo.InvariantCulture),r.PersianMonth.ToString(CultureInfo.InvariantCulture),
                Money(r.ProfitRial),r.ReportedRatePercent?.ToString("0.####",CultureInfo.InvariantCulture)??"",
                Money(r.BankInRial+r.SettlementInRial),Money(r.RecordedReturnRial),Money(r.BankInRial+r.SettlementInRial-r.RecordedReturnRial),
                r.ReportedAtUtc.ToString("O",CultureInfo.InvariantCulture),r.PaymentRequested?"requested":"not_requested",Money(r.PaidRial)})});
        }
        var now=clock.GetUtcNow();
        var movements=await db.Database.SqlQuery<Movement>($"""
            SELECT "InstructionId","ContractId","CaseId","Purpose","SourceKind","DestinationKind","AmountRial","ConfirmedAtUtc"
            FROM public.brokerage_confirmed_resource_movements WHERE "BrokerageId"={b} AND "ConfirmedAtUtc"<{now}
            ORDER BY "ConfirmedAtUtc" DESC,"InstructionId" LIMIT 10001
            """).ToListAsync(ct);
        if(movements.Count>10000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{scopeId=b,report="brokerage-resources",rows=movements.Select(r=>new[]{
            r.CaseId.ToString("D"),r.ContractId.ToString("D"),r.Purpose,r.SourceKind,r.DestinationKind,Money(r.AmountRial),
            r.ConfirmedAtUtc.ToString("O",CultureInfo.InvariantCulture)})});
    }

    public sealed record ProfitInput(Guid Id,int PersianYear,int PersianMonth,string? ProfitRial,string? ReportedRatePercent);
    private static bool ParseNumber(string? raw, bool rate,out decimal value)
    {
        value=0; if(raw is null||raw.Length>28||!Regex.IsMatch(raw,rate?@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]{1,4})?\z":@"\A-?(?:0|[1-9][0-9]*)\z"))return false;
        return decimal.TryParse(raw,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value)
            &&Math.Abs(value)<=(rate?10000m:99999999999999999999m);
    }
    internal static DateTimeOffset? PeriodEnd(int year,int month)
    {
        if(year is <1300 or >1600||month is <1 or >12)return null;
        try{
            var next=month==12?new PersianCalendar().ToDateTime(year+1,1,1,0,0,0,0):new PersianCalendar().ToDateTime(year,month+1,1,0,0,0,0);
            var zone=TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");
            return new DateTimeOffset(DateTime.SpecifyKind(next,DateTimeKind.Unspecified),zone.GetUtcOffset(next)).ToUniversalTime();
        }catch(ArgumentException){return null;}
    }
    private static async Task<IResult> SubmitReport(Guid brokerageId,ProfitInput input,ClaimsPrincipal p,IUserIdentityLookup users,
        CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!ManagerEnabled(config))return Results.NotFound();
        if(input.Id==Guid.Empty||brokerageId==Guid.Empty||!ParseNumber(input.ProfitRial,false,out var amount)||
            PeriodEnd(input.PersianYear,input.PersianMonth) is not {} cutoff)return Results.BadRequest();
        decimal? rate=null;if(input.ReportedRatePercent is not null){if(!ParseNumber(input.ReportedRatePercent,true,out var parsed))return Results.BadRequest();rate=parsed;}
        if(rate is {} statedRate&&statedRate!=0&&(amount==0||Math.Sign(statedRate)!=Math.Sign(amount)))return Results.BadRequest();
        var now=clock.GetUtcNow();if(cutoff>now)return Error(409,"brokerage_profit_period_not_completed");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockPartner(db,brokerageId,ct))return Results.NotFound();
        if(await ResolveAccess(config,db,brokerageId,p,users,ct,BrokerageProfitEmployeeCapabilities.ProfitsReport) is not {} actor)return Results.Forbid();
        if(await Partner(db,brokerageId,actor,ct) is null)return Results.NotFound();
        var existing=await Reports(db,brokerageId).Where(x=>x.PersianYear==input.PersianYear&&x.PersianMonth==input.PersianMonth).SingleOrDefaultAsync(ct);
        if(existing is not null){
            if(existing.Id==input.Id&&existing.ProfitRial==amount&&existing.ReportedRatePercent==rate)return Results.Ok(new{id=existing.Id});
            return Error(409,"brokerage_profit_period_already_reported");
        }
        var totals=await ResourceTotals(db,brokerageId,cutoff,ct);
        if(totals.EvidenceCount<=0||totals.BankInRial+totals.SettlementInRial<=0)return Error(409,"brokerage_resources_not_verified");
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.brokerage_monthly_profit_reports
            ("Id","BrokerageId","PersianYear","PersianMonth","ProfitRial","ReportedRatePercent","BankInRial","SettlementInRial","RecordedReturnRial",
            "ResourceEvidenceCount","ResourceFingerprint","PeriodEndUtc","ReportedBy","ReportedAtUtc")
            VALUES({input.Id},{brokerageId},{input.PersianYear},{input.PersianMonth},{amount},{rate},{totals.BankInRial},{totals.SettlementInRial},{totals.RecordedReturnRial},
                {totals.EvidenceCount},{totals.Fingerprint},{cutoff},{actor.UserId},{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(inserted!=1)return Error(409,"brokerage_profit_conflict");
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokerageMonthlyProfitReport",AggregateId=input.Id,ActorId=$"user:{actor.UserId:D}",
            Action="brokerage_monthly_profit_reported",Reason="Manager-declared realized monthly profit; no provider payment or journal.",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.Ok(new{id=input.Id});
    }

    private static async Task<IResult> RequestPayment(Guid brokerageId,Guid reportId,ClaimsPrincipal p,IUserIdentityLookup users,
        CharkhooneDbContext db,IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!ManagerEnabled(config))return Results.NotFound();
        if(reportId==Guid.Empty||brokerageId==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockPartner(db,brokerageId,ct))return Results.NotFound();
        if(await ResolveAccess(config,db,brokerageId,p,users,ct,BrokerageProfitEmployeeCapabilities.ProfitsRequest) is not {} actor)return Results.Forbid();
        if(await Partner(db,brokerageId,actor,ct) is null)return Results.NotFound();
        if(await Reports(db,brokerageId).Where(x=>x.Id==reportId).SingleOrDefaultAsync(ct) is not {} report)return Results.NotFound();
        var existing=await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM public.brokerage_monthly_profit_payment_requests WHERE "ReportId"={reportId} AND "BrokerageId"={brokerageId}
            """).SingleOrDefaultAsync(ct);
        if(existing!=Guid.Empty)return Results.Ok(new{id=reportId,paymentRequestId=existing});
        if(report.ProfitRial<=0)return Error(409,"brokerage_profit_not_payable");
        var totals=await ResourceTotals(db,brokerageId,report.PeriodEndUtc,ct);
        if(totals.EvidenceCount!=report.ResourceEvidenceCount||totals.Fingerprint!=report.ResourceFingerprint||
            totals.BankInRial!=report.BankInRial||totals.SettlementInRial!=report.SettlementInRial||totals.RecordedReturnRial!=report.RecordedReturnRial)
            return Error(409,"brokerage_profit_resource_evidence_changed");
        var requestId=Guid.NewGuid();var now=clock.GetUtcNow();
        if(now<report.ReportedAtUtc)return Error(409,"brokerage_profit_time_conflict");
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.brokerage_monthly_profit_payment_requests ("Id","ReportId","BrokerageId","RequestedBy","RequestedAtUtc")
            VALUES({requestId},{reportId},{brokerageId},{actor.UserId},{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(inserted!=1)return Error(409,"brokerage_profit_request_conflict");
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokerageMonthlyProfitPaymentRequest",AggregateId=requestId,ActorId=$"user:{actor.UserId:D}",
            Action="brokerage_monthly_profit_payment_requested",Reason="Payment request captured; requires separately authorized central payment execution.",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.Ok(new{id=reportId,paymentRequestId=requestId});
    }
}
