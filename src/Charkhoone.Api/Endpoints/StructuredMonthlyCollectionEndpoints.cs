using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Own structured monthly shares and immutable semantic requests. There is no
// checkout redirect, provider call, ledger write or debit authorization here.
internal static class StructuredMonthlyCollectionEndpoints
{
    private static bool Enabled(IConfiguration c)=>c.GetValue<bool>("StructuredMonthlyCollections:ReadEnabled");
    private static bool OrganizationEnabled(IConfiguration c)=>Enabled(c)&&c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&
        c.GetValue<bool>("OrganizationPanel:ReadEnabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:Enabled");
    internal static void MapStructuredMonthlyCollectionEndpoints(this RouteGroupBuilder api)
    {
        var tenant=api.MapGroup("/contracts/{contractId:guid}/structured-collections").RequireAuthorization();
        tenant.MapGet("",ReadTenant);
        tenant.MapPost("/{month:int}/request",RequestTenant).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        var org=api.MapGroup("/partners/organizations/{partnerId:guid}/cases/{consentId:guid}/structured-collections").RequireAuthorization();
        org.MapGet("",ReadOrganization);
        org.MapPost("/{month:int}/request",RequestOrganization).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }
    private static void Private(HttpContext http)=>http.Response.Headers.CacheControl="private, no-store";
    private static async Task<Guid?> Tenant(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!p.HasClaim("charkhoone_roles","customer")||p.FindAll("charkhoone_roles").Any(x=>x.Value!="customer")||p.FindAll("sub").Count()!=1||
            p.FindFirstValue("sub") is not {Length:>0 and <=256} subject)return null;
        return await users.FindInternalUserIdAsync(subject,ct);
    }
    private sealed record Scope(Guid Reference,Guid ContractId,Guid ActorId,Guid PayerId,string Purpose);
    public sealed class MonthlyRow
    {
        public Guid ContractId{get;set;}public Guid PayerPartyId{get;set;}public string ContractStatus{get;set;}="";
        public int ContractMonthNumber{get;set;}public decimal AmountRial{get;set;}public DateTimeOffset DueAtUtc{get;set;}
        public Guid? RequestId{get;set;}public decimal? PaidRial{get;set;}public DateTimeOffset? ConfirmedAtUtc{get;set;}
    }
    private static Task<List<MonthlyRow>> TenantRows(CharkhooneDbContext db,Guid contract,Guid actor,CancellationToken ct)=>
        db.Database.SqlQuery<MonthlyRow>($"""
            SELECT "ContractId","PayerPartyId","ContractStatus","ContractMonthNumber","AmountRial","DueAtUtc","RequestId","PaidRial","ConfirmedAtUtc"
            FROM public.structured_monthly_collection_read WHERE "ContractId"={contract} AND "ApplicantUserId"={actor}
              AND "PayerPartyId"={actor} AND "Purpose"='TenantMonthly' ORDER BY "ContractMonthNumber"
            """).ToListAsync(ct);
    private static Task<List<MonthlyRow>> OrganizationRows(CharkhooneDbContext db,Guid org,Guid consent,CancellationToken ct)=>
        db.Database.SqlQuery<MonthlyRow>($"""
            SELECT "ContractId","PayerPartyId","ContractStatus","ContractMonthNumber","AmountRial","DueAtUtc","RequestId","PaidRial","ConfirmedAtUtc"
            FROM public.structured_monthly_collection_read WHERE "OrganizationId"={org} AND "ConsentId"={consent}
              AND "PayerPartyId"={org} AND "Purpose"='OrganizationShare' ORDER BY "ContractMonthNumber"
            """).ToListAsync(ct);
    private static bool Complete(List<MonthlyRow> rows)=>rows.Count==12&&rows.Select(x=>x.ContractMonthNumber).SequenceEqual(Enumerable.Range(1,12))&&
        rows.All(x=>x.ContractId==rows[0].ContractId&&x.ContractStatus==rows[0].ContractStatus&&x.PayerPartyId==rows[0].PayerPartyId&&x.AmountRial>=0&&
            (x.PaidRial is null||x.PaidRial==x.AmountRial)&&(x.PaidRial is null)==(x.ConfirmedAtUtc is null));
    private static bool CanRequest(List<MonthlyRow> rows,MonthlyRow row,DateTimeOffset now)=>row.ContractStatus=="Active"&&row.AmountRial>0&&
        row.DueAtUtc<=now&&row.RequestId is null&&row.PaidRial is null&&
        rows.Where(x=>x.ContractMonthNumber<row.ContractMonthNumber).All(x=>x.AmountRial==0||x.PaidRial==x.AmountRial);
    private static string Money(decimal v)=>v.ToString("0",CultureInfo.InvariantCulture);
    private static IResult Read(Guid scopeId,List<MonthlyRow> rows,DateTimeOffset now)=>Results.Ok(new{scopeId,items=rows.Select(x=>new{
        x.ContractMonthNumber,x.DueAtUtc,amountRial=Money(x.AmountRial),x.RequestId,paidRial=Money(x.PaidRial??0),x.ConfirmedAtUtc,
        canRequest=CanRequest(rows,x,now)})});
    private static Task<Guid> LockContract(CharkhooneDbContext db,Guid id,CancellationToken ct)=>db.Database.SqlQuery<Guid>($"""
        SELECT "Id" AS "Value" FROM public.lease_contracts WHERE "Id"={id} FOR UPDATE
        """).SingleOrDefaultAsync(ct);
    private static Guid RequestId(Scope s,int month)=>Guid.ParseExact(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"ck-structured-monthly-collection-v1:{s.ContractId:D}:{month.ToString(CultureInfo.InvariantCulture)}:{s.Purpose}")).AsSpan(0,16)),"N");
    private static bool EmptyRequest(HttpRequest request)=>request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody==false;
    private static async Task<IResult> Capture(CharkhooneDbContext db,Scope scope,List<MonthlyRow> rows,int month,DateTimeOffset now,CancellationToken ct)
    {
        if(!Complete(rows))return Results.NotFound();
        var row=rows[month-1];var id=RequestId(scope,month);
        if(row.RequestId is {} existing)return existing==id?Results.Ok(new{id}):Results.Conflict();
        if(!CanRequest(rows,row,now))return Results.Conflict(new{code="structured_collection_unavailable"});
        var affected=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.structured_monthly_collection_requests("Id","ContractId","ContractMonthNumber","Purpose","PayerPartyId","AmountRial","RequestedBy","RequestedAtUtc")
            VALUES({id},{scope.ContractId},{month},{scope.Purpose},{scope.PayerId},{row.AmountRial},{scope.ActorId},{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(affected!=1)return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="StructuredMonthlyCollectionRequest",AggregateId=id,
            ActorId=$"user:{scope.ActorId:D}",Action="structured_monthly_collection_requested",Reason="Exact own monthly share request; separate provider authority required.",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);return Results.Ok(new{id});
    }
    private static async Task<IResult> ReadTenant(Guid contractId,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        Private(http);if(!Enabled(config))return Results.NotFound();if(await Tenant(p,users,ct) is not {} actor)return Results.Forbid();
        if(contractId==Guid.Empty)return Results.BadRequest();var rows=await TenantRows(db,contractId,actor,ct);
        return Complete(rows)?Read(contractId,rows,clock.GetUtcNow()):Results.NotFound();
    }
    private static async Task<IResult> RequestTenant(Guid contractId,int month,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        Private(http);if(!Enabled(config))return Results.NotFound();if(await Tenant(p,users,ct) is not {} actor)return Results.Forbid();
        if(contractId==Guid.Empty||month is <1 or >12||!EmptyRequest(request))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!Complete(await TenantRows(db,contractId,actor,ct))||await LockContract(db,contractId,ct)==Guid.Empty)return Results.NotFound();
        var result=await Capture(db,new(contractId,contractId,actor,actor,"TenantMonthly"),await TenantRows(db,contractId,actor,ct),month,clock.GetUtcNow(),ct);
        if(result is IStatusCodeHttpResult{StatusCode:200})await tx.CommitAsync(ct);return result;
    }
    private static async Task<IResult> ReadOrganization(Guid partnerId,Guid consentId,ClaimsPrincipal p,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        Private(http);if(!OrganizationEnabled(config))return Results.NotFound();
        if(p.HasClaim("charkhoone_roles","customer")||p.FindAll("sub").Count()!=1||OrganizationPlanAcceptanceEndpoints.VerifiedMobile(p) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||consentId==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await OrganizationPlanAcceptanceEndpoints.LockOrg(db,partnerId,ct)==Guid.Empty||
            await OrganizationPlanAcceptanceEndpoints.Manager(db,partnerId,p.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        var rows=await OrganizationRows(db,partnerId,consentId,ct);await tx.CommitAsync(ct);
        return Complete(rows)?Read(consentId,rows,clock.GetUtcNow()):Results.NotFound();
    }
    private static async Task<IResult> RequestOrganization(Guid partnerId,Guid consentId,int month,HttpRequest request,ClaimsPrincipal p,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        Private(http);if(!OrganizationEnabled(config))return Results.NotFound();
        if(p.HasClaim("charkhoone_roles","customer")||p.FindAll("sub").Count()!=1||OrganizationPlanAcceptanceEndpoints.VerifiedMobile(p) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||consentId==Guid.Empty||month is <1 or >12||!EmptyRequest(request))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await OrganizationPlanAcceptanceEndpoints.LockOrg(db,partnerId,ct)==Guid.Empty||
            await OrganizationPlanAcceptanceEndpoints.Manager(db,partnerId,p.FindFirstValue("sub")!,mobile,ct) is not {} manager)return Results.NotFound();
        var rows=await OrganizationRows(db,partnerId,consentId,ct);
        if(!Complete(rows)||await LockContract(db,rows[0].ContractId,ct)==Guid.Empty)return Results.NotFound();
        var result=await Capture(db,new(consentId,rows[0].ContractId,manager.UserId,partnerId,"OrganizationShare"),
            await OrganizationRows(db,partnerId,consentId,ct),month,clock.GetUtcNow(),ct);
        if(result is IStatusCodeHttpResult{StatusCode:200})await tx.CommitAsync(ct);return result;
    }
}
