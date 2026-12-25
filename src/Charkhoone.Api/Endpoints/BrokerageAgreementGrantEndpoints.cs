using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class BrokerageAgreementGrantEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        var r=api.MapGroup("/admin/brokerages/{brokerageId:guid}/managers/{userId:guid}/agreement-read-grant")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        r.MapGet("",Read);
        r.MapPut("",(Guid brokerageId,Guid userId,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>Mutate(brokerageId,userId,request,principal,users,db,config,time,false,ct));
        r.MapPost("/revoke",(Guid brokerageId,Guid userId,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>Mutate(brokerageId,userId,request,principal,users,db,config,time,true,ct));
    }
    private static bool Enabled(IConfiguration c)=>c.GetValue<bool>("CentralBrokerageRegistry:Enabled")&&c.GetValue<bool>("BrokeragePortal:GrantAdministrationEnabled");
    private static Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup u,CancellationToken ct)=>p.FindFirstValue("sub") is {Length:>0} s?u.FindInternalUserIdAsync(s,ct):Task.FromResult<Guid?>(null);
    internal sealed class GrantRow {public Guid BrokerageId{get;set;}public Guid UserId{get;set;}public DateTimeOffset AuthorizedAtUtc{get;set;}public DateTimeOffset? RevokedAtUtc{get;set;}}
    internal sealed class Target {public string Subject{get;set;}="";public DateTimeOffset UpdatedAtUtc{get;set;}}
    private static Task<GrantRow?> Get(CharkhooneDbContext db,Guid b,Guid u,CancellationToken ct)=>db.Database.SqlQuery<GrantRow>($"""
        SELECT "BrokerageId","UserId","AuthorizedAtUtc","RevokedAtUtc" FROM brokerage_agreement_read_grants WHERE "BrokerageId"={b} AND "UserId"={u}
        """).SingleOrDefaultAsync(ct);
    internal static async Task<bool> IsGranted(CharkhooneDbContext db,Guid b,Guid u,CancellationToken ct)=>await db.Database.SqlQuery<bool>($"""
        SELECT EXISTS(SELECT 1 FROM brokerage_agreement_read_grants g
          JOIN brokerage_staff s ON s."BrokerageId"=g."BrokerageId" AND s."UserId"=g."UserId"
          JOIN brokerage_partners p ON p."Id"=s."BrokerageId" JOIN users u ON u."Id"=s."UserId"
          WHERE g."BrokerageId"={b} AND g."UserId"={u} AND g."RevokedAtUtc" IS NULL AND p."IsActive" AND s."IsActive" AND s."Role"='manager'
            AND s."UpdatedAtUtc"=g."MembershipUpdatedAtUtc" AND u."OidcSubject"=g."Subject") AS "Value"
        """).SingleAsync(ct);
    private static async Task<IResult> Read(Guid brokerageId,Guid userId,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();if(await Actor(principal,users,ct) is null)return Results.Forbid();
        if(brokerageId==Guid.Empty||userId==Guid.Empty)return Results.BadRequest();
        var result=await Get(db,brokerageId,userId,ct);return result is null?Results.NotFound():Results.Ok(result);
    }
    private static async Task<IResult> Mutate(Guid b,Guid u,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,bool revoke,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(b==Guid.Empty||u==Guid.Empty||req.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        if(actor==u)return Results.Conflict();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM brokerage_partners WHERE \"Id\"={b} FOR UPDATE").SingleOrDefaultAsync(ct)==Guid.Empty)return Results.NotFound();
        var existing=await Get(db,b,u,ct);var now=time.GetUtcNow();
        if(revoke){if(existing is null)return Results.NotFound();if(existing.RevokedAtUtc is not null)return Results.NoContent();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE brokerage_agreement_read_grants SET \"RevokedBy\"={actor},\"RevokedAtUtc\"={now} WHERE \"BrokerageId\"={b} AND \"UserId\"={u} AND \"RevokedAtUtc\" IS NULL",ct);
        }else{
            var target=await db.Database.SqlQuery<Target>($"""
                SELECT u."OidcSubject" AS "Subject",s."UpdatedAtUtc" FROM brokerage_staff s JOIN brokerage_partners p ON p."Id"=s."BrokerageId" JOIN users u ON u."Id"=s."UserId"
                WHERE p."Id"={b} AND p."IsActive" AND s."UserId"={u} AND s."Role"='manager' AND s."IsActive" AND u."OidcSubject"<>''
                """).SingleOrDefaultAsync(ct);
            if(target is null)return Results.NotFound();
            if(existing is not null)return await IsGranted(db,b,u,ct)?Results.NoContent():Results.Conflict();
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO brokerage_agreement_read_grants (\"BrokerageId\",\"UserId\",\"Subject\",\"MembershipUpdatedAtUtc\",\"AuthorizedBy\",\"AuthorizedAtUtc\") VALUES ({b},{u},{target.Subject},{target.UpdatedAtUtc},{actor},{now})",ct);
        }
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokeragePartner",AggregateId=b,ActorId=$"user:{actor:D}",Action=revoke?"brokerage_agreement_read_revoked":"brokerage_agreement_read_granted",Reason=$"target:{u:D}",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
}
