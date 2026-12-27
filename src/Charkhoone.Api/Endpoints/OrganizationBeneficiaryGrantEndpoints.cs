using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class OrganizationBeneficiaryGrantEndpoints
{
    internal static void Map(RouteGroupBuilder api){
        var r=api.MapGroup("/admin/organizations/{partnerId:guid}/manager-nominations/{nominationId:guid}/organization-beneficiary-grant").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        r.MapGet("",Read);
        r.MapPut("",(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>Mutate(partnerId,nominationId,request,principal,users,db,config,time,false,ct));
        r.MapPost("/revoke",(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>Mutate(partnerId,nominationId,request,principal,users,db,config,time,true,ct));
    }
    private static bool Enabled(IConfiguration c)=>c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&c.GetValue<bool>("OrganizationBeneficiaryRoster:GrantAdministrationEnabled");
    private static Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup u,CancellationToken ct)=>p.FindFirstValue("sub") is {Length:>0} s?u.FindInternalUserIdAsync(s,ct):Task.FromResult<Guid?>(null);
    internal sealed class GrantRow {public Guid NominationId{get;set;}public Guid UserId{get;set;}public Guid PartnerId{get;set;}public DateTimeOffset AuthorizedAtUtc{get;set;}public DateTimeOffset? RevokedAtUtc{get;set;}}
    internal sealed class Target {public Guid UserId{get;set;}public string Subject{get;set;}="";}
    private static Task<GrantRow?> Get(CharkhooneDbContext db,Guid p,Guid n,CancellationToken ct)=>db.Database.SqlQuery<GrantRow>($"""
        SELECT g."NominationId",n."UserId",n."PartnerId",g."AuthorizedAtUtc",g."RevokedAtUtc" FROM central_organization_beneficiary_grants g JOIN central_organization_manager_nominations n ON n."Id"=g."NominationId" WHERE n."PartnerId"={p} AND g."NominationId"={n}
        """).SingleOrDefaultAsync(ct);
    private static async Task<IResult> Read(Guid partnerId,Guid nominationId,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct){
      http.Response.Headers.CacheControl="private, no-store";if(!Enabled(config))return Results.NotFound();if(await Actor(principal,users,ct) is null)return Results.Forbid();if(partnerId==Guid.Empty||nominationId==Guid.Empty)return Results.BadRequest();
      var grant=await Get(db,partnerId,nominationId,ct);return grant is null?Results.NotFound():Results.Ok(grant);
    }
    private static async Task<IResult> Mutate(Guid p,Guid n,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,bool revoke,CancellationToken ct){
      if(!Enabled(config))return Results.NotFound();if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
      if(p==Guid.Empty||n==Guid.Empty||req.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
      await using var tx=await db.Database.BeginTransactionAsync(ct);
      if(await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM central_organization_directory WHERE \"Id\"={p} FOR UPDATE").SingleOrDefaultAsync(ct)==Guid.Empty)return Results.NotFound();
      var prior=await Get(db,p,n,ct);var now=time.GetUtcNow();
      if(revoke){if(prior is null)return Results.NotFound();if(prior.RevokedAtUtc is not null)return Results.NoContent();await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE central_organization_beneficiary_grants SET \"RevokedBy\"={actor},\"RevokedAtUtc\"={now} WHERE \"NominationId\"={n} AND \"RevokedAtUtc\" IS NULL",ct);}
      else{
          var target=await db.Database.SqlQuery<Target>($"""
            SELECT n."UserId",u."OidcSubject" AS "Subject" FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId"
            WHERE n."Id"={n} AND n."PartnerId"={p} AND n."CancelledAtUtc" IS NULL AND u."OidcSubject"<>''
            AND EXISTS(SELECT 1 FROM central_organization_read_grants g WHERE g."NominationId"=n."Id" AND g."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL)
            AND EXISTS(SELECT 1 FROM central_account_provisioning e WHERE e."Subject"::text=u."OidcSubject" AND e."Category"='organization-manager' AND e."OrganizationId"={p} AND e."State"='created' AND e."ActivationState"='activated')
            AND NOT EXISTS(SELECT 1 FROM central_account_provisioning e WHERE e."Subject"::text=u."OidcSubject" AND(e."Category"<>'organization-manager' OR e."OrganizationId" IS DISTINCT FROM {p} OR e."State"<>'created' OR e."ActivationState"<>'activated'))
            """).SingleOrDefaultAsync(ct);
          if(target is null)return Results.NotFound();if(target.UserId==actor)return Results.Conflict();
          if(prior is not null)return prior.RevokedAtUtc is null&&await db.Database.SqlQuery<bool>($"SELECT EXISTS(SELECT 1 FROM central_organization_beneficiary_grants WHERE \"NominationId\"={n} AND \"Subject\"={target.Subject}) AS \"Value\"").SingleAsync(ct)?Results.NoContent():Results.Conflict();
          await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO central_organization_beneficiary_grants (\"NominationId\",\"Subject\",\"AuthorizedBy\",\"AuthorizedAtUtc\") VALUES ({n},{target.Subject},{actor},{now})",ct);
      }
      db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="OrganizationPartner",AggregateId=p,ActorId=$"user:{actor:D}",Action=revoke?"organization_beneficiary_roster_revoked":"organization_beneficiary_roster_granted",Reason=$"nomination:{n:D}",OccurredAtUtc=now});
      await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
}
