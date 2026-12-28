using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;
internal static class OrganizationMemberPlanAssignmentEndpoints
{
    internal static bool Enabled(IConfiguration c)=>c.GetValue<bool>("OrganizationPlanAcceptance:MemberAssignmentsEnabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:Enabled")&&c.GetValue<bool>("OrganizationPanel:ReadEnabled")&&c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled");
    internal static void Map(RouteGroupBuilder api){
        var group=api.MapGroup("/partners/organizations/{org:guid}/member-plans").RequireAuthorization();
        group.MapGet("",Read);
        group.MapPost("",Assign).RequireRateLimiting(Charkhoone.Api.Security.ApiRateLimitPolicies.SensitiveMutation);
        group.MapPost("/{id:guid}/revoke",Revoke).RequireRateLimiting(Charkhoone.Api.Security.ApiRateLimitPolicies.SensitiveMutation);
    }
    private static async Task<OrganizationPlanAcceptanceEndpoints.ManagerRow?> Manager(CharkhooneDbContext db,Guid org,ClaimsPrincipal p,CancellationToken ct){
        if(p.HasClaim("charkhoone_roles","customer")||OrganizationPlanAcceptanceEndpoints.VerifiedMobile(p) is not {} mobile)return null;
        if(await OrganizationPlanAcceptanceEndpoints.LockOrg(db,org,ct)==Guid.Empty)return null;
        var m=await OrganizationPlanAcceptanceEndpoints.Manager(db,org,p.FindFirstValue("sub")!,mobile,ct);if(m is null)return null;
        var rosterGrant=await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.central_organization_beneficiary_grants WHERE "NominationId"={m.NominationId} AND "Subject"={p.FindFirstValue("sub")!} AND "RevokedAtUtc" IS NULL) AS "Value"
            """).SingleAsync(ct);
        return rosterGrant?m:null;
    }
    public sealed class Member{public Guid Id{get;set;}public string? FirstName{get;set;}public string? LastName{get;set;}}
    public sealed class Plan{public Guid Id{get;set;}public string Title{get;set;}="";public string Version{get;set;}="";public string BankName{get;set;}="";public int TermMonths{get;set;}public string InterestTerms{get;set;}="";}
    public sealed class Assignment{public Guid Id{get;set;}public Guid RosterId{get;set;}public Guid PlanVersionId{get;set;}public int OrganizationShareBps{get;set;}}
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AssignmentInput(Guid Id,Guid RosterId,Guid PlanVersionId,int OrganizationShareBps);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AssignRequest(AssignmentInput[] Items,bool Confirm);
    private static Task<List<Plan>> Plans(CharkhooneDbContext db,Guid org,CancellationToken ct)=>db.Database.SqlQuery<Plan>($"""
        SELECT v."Id",v."Title",v."Version",b."Name" AS "BankName",v."TermMonths",v."InterestTerms"
        FROM public.bank_loan_plan_versions v JOIN public.bank_loan_plan_organizations o ON o."PlanVersionId"=v."Id"
        JOIN public.central_bank_directory b ON b."BankId"=v."BankId" WHERE o."OrganizationId"={org} AND v."Scope"='Organizational'
        AND v."Status"='Published' AND v."StructuredDetailsJson" IS NOT NULL ORDER BY b."Name",v."Title",v."Id" LIMIT 501
        """).ToListAsync(ct);
    private static async Task<IResult> Read(Guid org,ClaimsPrincipal p,IConfiguration c,HttpResponse response,CharkhooneDbContext db,CancellationToken ct){
        response.Headers.CacheControl="private, no-store";
        if(!Enabled(c))return Results.NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var manager=await Manager(db,org,p,ct);if(manager is null)return Results.NotFound();
        var members=await db.Database.SqlQuery<Member>($"""
          SELECT "Id","FirstName","LastName" FROM public.organization_beneficiary_roster WHERE "OrganizationId"={org} AND "RevokedAtUtc" IS NULL ORDER BY "AddedAtUtc" DESC,"Id" LIMIT 501
          """).ToListAsync(ct);
        var plans=await Plans(db,org,ct);
        if(members.Count>500||plans.Count>500)return Results.Conflict();
        var assignments=await db.Database.SqlQuery<Assignment>($"""
          SELECT a."Id",a."RosterId",a."PlanVersionId",a."OrganizationShareBps" FROM public.organization_plan_acceptances a
          JOIN public.organization_beneficiary_roster r ON r."Id"=a."RosterId" AND r."OrganizationId"=a."OrganizationId"
          WHERE a."OrganizationId"={org} AND a."RosterId" IS NOT NULL AND a."RevokedAtUtc" IS NULL AND r."RevokedAtUtc" IS NULL ORDER BY a."Id" LIMIT 5001
          """).ToListAsync(ct);
        if(assignments.Count>5000)return Results.Conflict();
        await tx.CommitAsync(ct);return Results.Ok(new{organizationId=org,organizationName=manager.OrganizationName,members,plans,assignments});
    }
    private static async Task<IResult> Assign(Guid org,AssignRequest input,ClaimsPrincipal p,IConfiguration c,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct){
        if(!Enabled(c))return Results.NotFound();
        if(!input.Confirm||input.Items is not {Length:>0 and <=100}||input.Items.Any(a=>a is null||a.Id==Guid.Empty||a.RosterId==Guid.Empty||a.PlanVersionId==Guid.Empty||a.OrganizationShareBps is <0 or >10000)||input.Items.Select(a=>a.Id).Distinct().Count()!=input.Items.Length||input.Items.Select(a=>(a.RosterId,a.PlanVersionId)).Distinct().Count()!=input.Items.Length)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var m=await Manager(db,org,p,ct);if(m is null)return Results.NotFound();
        var now=clock.GetUtcNow();
        foreach(var a in input.Items.OrderBy(x=>x.PlanVersionId).ThenBy(x=>x.RosterId)){
          var eligible=await db.Database.SqlQuery<Guid>($"""
            SELECT v."Id" AS "Value" FROM public.bank_loan_plan_versions v JOIN public.bank_loan_plan_organizations o ON o."PlanVersionId"=v."Id"
              JOIN public.organization_beneficiary_roster r ON r."OrganizationId"=o."OrganizationId"
              WHERE v."Id"={a.PlanVersionId} AND v."Scope"='Organizational' AND v."Status"='Published' AND v."StructuredDetailsJson" IS NOT NULL
              AND o."OrganizationId"={org} AND r."Id"={a.RosterId} AND r."RevokedAtUtc" IS NULL FOR SHARE OF v,r
            """).SingleOrDefaultAsync(ct);
          if(eligible==Guid.Empty)return Results.NotFound();
          var existing=await db.Database.SqlQuery<Assignment>($"""
             SELECT "Id","RosterId","PlanVersionId","OrganizationShareBps" FROM public.organization_plan_acceptances WHERE "OrganizationId"={org}
              AND "RosterId"={a.RosterId} AND "PlanVersionId"={a.PlanVersionId} AND "RevokedAtUtc" IS NULL
             """).SingleOrDefaultAsync(ct);
          if(existing is not null){if(existing.Id==a.Id&&existing.OrganizationShareBps==a.OrganizationShareBps)continue;return Results.Conflict();}
          var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.organization_plan_acceptances ("Id","OrganizationId","RosterId","PlanVersionId","OrganizationShareBps","AcceptedNominationId","AcceptedBy","AcceptedAtUtc")
            VALUES({a.Id},{org},{a.RosterId},{a.PlanVersionId},{a.OrganizationShareBps},{m.NominationId},{m.UserId},{now}) ON CONFLICT DO NOTHING
            """,ct);
          if(count!=1)return Results.Conflict();
          db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateId=a.Id,AggregateType="OrganizationPlanAcceptance",ActorId=$"user:{m.UserId:D}",Action="organization_member_plan_assigned",Reason=$"organization:{org:D}",OccurredAtUtc=now});
        }
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static async Task<IResult> Revoke(Guid org,Guid id,ClaimsPrincipal p,IConfiguration c,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct){
        if(!Enabled(c))return Results.NotFound();await using var tx=await db.Database.BeginTransactionAsync(ct);
        var m=await Manager(db,org,p,ct);if(m is null)return Results.NotFound();var now=clock.GetUtcNow();
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
           UPDATE public.organization_plan_acceptances SET "RevokedBy"={m.UserId},"RevokedAtUtc"={now} WHERE "Id"={id} AND "OrganizationId"={org} AND "RosterId" IS NOT NULL AND "RevokedAtUtc" IS NULL
           """,ct);
        if(count!=1)return Results.NotFound();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateId=id,AggregateType="OrganizationPlanAcceptance",ActorId=$"user:{m.UserId:D}",Action="organization_member_plan_revoked",Reason=$"organization:{org:D}",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
}
