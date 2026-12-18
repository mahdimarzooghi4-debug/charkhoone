using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class AdminRevenueAgreementEndpoints
{
    internal static void Map(RouteGroupBuilder settings)
    {
        settings.MapGet("/revenue-agreements/{kind}/{partnerId:guid}",ReadAsync);
        settings.MapPost("/revenue-agreements/{kind}/{partnerId:guid}",RegisterAsync);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AgreementWrite(Guid Id,string? ContractReference,string? RatePercent,DateOnly StartsOn,DateOnly? EndsOn);

    public sealed class AgreementRow
    {
        public Guid Id {get;set;}
        public string ContractReference {get;set;}="";
        public string RatePercent {get;set;}="";
        public DateOnly StartsOn {get;set;}
        public DateOnly? EndsOn {get;set;}
        public DateTimeOffset RecordedAtUtc {get;set;}
    }

    private static bool ValidKind(string kind)=>kind is "banks" or "brokerages";
    private static bool Enabled(IConfiguration configuration)=>configuration.GetValue<bool>("AdminCatalog:Enabled");
    private static Task<Guid?> ResolveActor(ClaimsPrincipal principal,IUserIdentityLookup users,CancellationToken ct)=>
        principal.FindFirstValue("sub") is {Length:>0} subject?users.FindInternalUserIdAsync(subject,ct):Task.FromResult<Guid?>(null);

    private static Task<string?> PartnerName(CharkhooneDbContext db,string kind,Guid id,CancellationToken ct)=>
        kind=="banks"
            ?db.Database.SqlQuery<string>($"""SELECT "Name" AS "Value" FROM central_bank_directory WHERE "Id"={id}""").SingleOrDefaultAsync(ct)
            :db.Database.SqlQuery<string>($"""SELECT "Name" AS "Value" FROM brokerage_partners WHERE "Id"={id}""").SingleOrDefaultAsync(ct);

    private static async Task<IResult> ReadAsync(string kind,Guid partnerId,int? page,CharkhooneDbContext db,
        IConfiguration config,ClaimsPrincipal principal,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is null)return Results.Forbid();
        var number=page??1;
        if(!ValidKind(kind)||partnerId==Guid.Empty||number is <1 or >10000)return Results.BadRequest();
        var name=await PartnerName(db,kind,partnerId,ct);
        if(name is null)return Results.NotFound();
        var rows=await db.Database.SqlQuery<AgreementRow>($"""
            SELECT "Id","ContractReference","RatePercent"::text AS "RatePercent","StartsOn","EndsOn","RecordedAtUtc"
            FROM partner_revenue_agreements
            WHERE ({kind}='banks' AND "BankDirectoryId"={partnerId}) OR ({kind}='brokerages' AND "BrokerageId"={partnerId})
            ORDER BY "StartsOn" DESC,"Id" LIMIT 26 OFFSET {(number-1)*25}
            """).ToListAsync(ct);
        return Results.Ok(new {partnerId,kind,partnerName=name,page=number,hasMore=rows.Count>25,items=rows.Take(25)});
    }

    private static async Task<IResult> RegisterAsync(string kind,Guid partnerId,AgreementWrite input,CharkhooneDbContext db,
        IConfiguration config,ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(!ValidKind(kind)||partnerId==Guid.Empty||input.Id==Guid.Empty||
            string.IsNullOrWhiteSpace(input.ContractReference)||input.ContractReference.Length>120||
            input.ContractReference!=input.ContractReference.Trim()||input.ContractReference.Any(char.IsControl)||
            !decimal.TryParse(input.RatePercent,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var rate)||
            rate<0||rate>100||decimal.Round(rate,4)!=rate||
            input.StartsOn==default||input.EndsOn<input.StartsOn)return Results.BadRequest();
        if(await PartnerName(db,kind,partnerId,ct) is null)return Results.NotFound();
        var now=clock.GetUtcNow();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO partner_revenue_agreements ("Id","BankDirectoryId","BrokerageId","ContractReference","RatePercent","StartsOn","EndsOn","RecordedBy","RecordedAtUtc")
            VALUES ({input.Id},CASE WHEN {kind}='banks' THEN {partnerId} ELSE NULL END,CASE WHEN {kind}='brokerages' THEN {partnerId} ELSE NULL END,{input.ContractReference},{rate},{input.StartsOn},{input.EndsOn},{actor},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(count!=1)return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateId=input.Id,AggregateType="PartnerRevenueAgreement",
            ActorId=$"user:{actor:D}",Action="partner_revenue_agreement_recorded",Reason="contract_reference_and_rate",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
