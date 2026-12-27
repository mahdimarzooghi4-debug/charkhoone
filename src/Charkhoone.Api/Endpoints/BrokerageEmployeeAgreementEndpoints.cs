using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Employee read capability is an explicit grant intersected with both the
// employee's live scoped membership and the granting manager's existing
// independently authorized agreement-read grant. It cannot grant fund access.
internal static class BrokerageEmployeeAgreementEndpoints
{
    internal static void Map(RouteGroupBuilder route)
    {
        route.MapGet("/{brokerageId:guid}/staff/employee-agreement-grants",ListGrants);
        route.MapPut("/{brokerageId:guid}/staff/{employeeId:guid}/agreement-access", (Guid brokerageId,Guid employeeId,HttpContext http,ClaimsPrincipal principal,
            IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            Mutate(brokerageId,employeeId,http,principal,users,db,provisioning,config,time,false,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/{brokerageId:guid}/staff/{employeeId:guid}/agreement-access/revoke",(Guid brokerageId,Guid employeeId,HttpContext http,ClaimsPrincipal principal,
            IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            Mutate(brokerageId,employeeId,http,principal,users,db,provisioning,config,time,true,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/{brokerageId:guid}/employee-agreements",ReadAgreements);
    }
    private static bool Enabled(IConfiguration config)=>BrokerageEmployeePortalEndpoints.Enabled(config)&&
        config.GetValue<bool>("BrokeragePortal:AgreementReadEnabled")&&config.GetValue<bool>("BrokerageStaff:EmployeeAgreementReadEnabled");
    private static void Private(HttpContext http)=>http.Response.Headers.CacheControl="private, no-store";
    internal static async Task<StaffDelegationActor?> Manager(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(p.FindAll("charkhoone_roles").Count()!=1||!p.HasClaim("charkhoone_roles","brokerage-staff-manager")||
            p.FindAll("sub").Count()!=1||p.FindAll("phone_number").Count()!=1||p.FindAll("phone_number_verified").Count()!=1||
            !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            p.FindFirstValue("sub") is not {} subject||p.FindFirstValue("phone_number") is not {} mobile||
            await BrokerageStaffEndpoints.ResolveManagerAsync(p,users,ct) is not {} actor)return null;
        return new(actor,subject,mobile);
    }
    private sealed class EmployeeBinding
    {
        public string Subject {get;set;}="";
        public DateTimeOffset MembershipUpdatedAtUtc {get;set;}
    }
    private sealed class ManagerGrant
    {
        public string Subject {get;set;}="";
        public DateTimeOffset MembershipUpdatedAtUtc {get;set;}
        public DateTimeOffset AuthorizedAtUtc {get;set;}
    }
    private sealed class ActiveGrant
    {
        public Guid Id {get;set;}
        public Guid EmployeeUserId {get;set;}
        public Guid ManagerUserId {get;set;}
    }

    private static Task<EmployeeBinding?> Employee(CharkhooneDbContext db,Guid b,Guid u,CancellationToken ct)=>
        db.Database.SqlQuery<EmployeeBinding>($"""
            SELECT u."OidcSubject" AS "Subject",s."UpdatedAtUtc" AS "MembershipUpdatedAtUtc"
            FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE s."BrokerageId"={b} AND s."UserId"={u} AND s."IsActive" AND s."Role" IN ('viewer','operations')
                AND p."Category"='brokerage-staff' AND p."BrokerageId"={b} AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
                AND p."State"='created' AND p."ActivationState"='activated'
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=u."Id" AND x."IsActive" AND x."BrokerageId"<>{b})
            """).SingleOrDefaultAsync(ct);

    private static Task<ManagerGrant?> Upstream(CharkhooneDbContext db,Guid b,Guid u,CancellationToken ct)=>
        db.Database.SqlQuery<ManagerGrant>($"""
            SELECT g."Subject",g."MembershipUpdatedAtUtc",g."AuthorizedAtUtc"
            FROM brokerage_agreement_read_grants g JOIN brokerage_staff s ON s."BrokerageId"=g."BrokerageId" AND s."UserId"=g."UserId"
            JOIN users u ON u."Id"=s."UserId" JOIN brokerage_partners p ON p."Id"=s."BrokerageId"
            WHERE g."BrokerageId"={b} AND g."UserId"={u} AND g."RevokedAtUtc" IS NULL
              AND p."IsActive" AND s."Role"='manager' AND s."IsActive" AND u."OidcSubject"=g."Subject" AND s."UpdatedAtUtc"=g."MembershipUpdatedAtUtc"
            """).SingleOrDefaultAsync(ct);

    private static Task<List<Guid>> Valid(CharkhooneDbContext db,Guid b,Guid? employee,CancellationToken ct)=>
        db.Database.SqlQuery<Guid>($"""
            SELECT g."EmployeeUserId" AS "Value" FROM brokerage_employee_agreement_grants g
            JOIN brokerage_partners b ON b."Id"=g."BrokerageId"
            JOIN brokerage_staff e ON e."BrokerageId"=g."BrokerageId" AND e."UserId"=g."EmployeeUserId"
            JOIN users eu ON eu."Id"=e."UserId"
            JOIN central_account_provisioning ep ON ep."Subject"::text=eu."OidcSubject"
            JOIN brokerage_staff m ON m."BrokerageId"=g."BrokerageId" AND m."UserId"=g."ManagerUserId"
            JOIN users mu ON mu."Id"=m."UserId"
            JOIN central_account_provisioning mp ON mp."Subject"::text=mu."OidcSubject"
            JOIN brokerage_agreement_read_grants a ON a."BrokerageId"=g."BrokerageId" AND a."UserId"=g."ManagerUserId"
            WHERE g."BrokerageId"={b} AND ({employee}::uuid IS NULL OR g."EmployeeUserId"={employee}) AND g."RevokedAtUtc" IS NULL
                AND b."IsActive" AND e."IsActive" AND e."Role" IN ('viewer','operations') AND e."UpdatedAtUtc"=g."EmployeeMembershipUpdatedAtUtc" AND eu."OidcSubject"=g."EmployeeSubject"
                AND ep."Category"='brokerage-staff' AND ep."BrokerageId"=b."Id" AND ep."State"='created' AND ep."ActivationState"='activated'
                AND ep."BankId" IS NULL AND ep."OrganizationId" IS NULL
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=ep."Subject" AND x."Id"<>ep."Id")
                AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=eu."Id" AND x."IsActive" AND x."BrokerageId"<>b."Id")
                AND m."Role"='manager' AND m."IsActive" AND m."UpdatedAtUtc"=g."ManagerMembershipUpdatedAtUtc" AND mu."OidcSubject"=g."ManagerSubject"
                AND mp."Category"='brokerage-manager' AND mp."BrokerageId"=b."Id" AND mp."State"='created' AND mp."ActivationState"='activated'
                AND mp."BankId" IS NULL AND mp."OrganizationId" IS NULL
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=mp."Subject" AND x."Id"<>mp."Id")
                AND a."RevokedAtUtc" IS NULL AND a."AuthorizedAtUtc"=g."UpstreamAuthorizedAtUtc" AND a."Subject"=mu."OidcSubject" AND a."MembershipUpdatedAtUtc"=m."UpdatedAtUtc"
            """).ToListAsync(ct);
    internal static async Task<bool> IsGranted(IConfiguration config,CharkhooneDbContext db,Guid b,Guid employee,CancellationToken ct)=>
        Enabled(config)&&(await Valid(db,b,employee,ct)).Count==1;

    private static async Task<IResult> ListGrants(Guid brokerageId,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,
        CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration config,CancellationToken ct)
    {
        Private(http);if(!Enabled(config))return Results.NotFound();
        if(await Manager(principal,users,ct) is not {} actor)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedBrokerageManagerAsync(brokerageId,actor,ct))return Results.NotFound();
        var rows=await db.Database.SqlQuery<ActiveGrant>($"""
            SELECT "Id","EmployeeUserId","ManagerUserId" FROM brokerage_employee_agreement_grants
            WHERE "BrokerageId"={brokerageId} AND "RevokedAtUtc" IS NULL ORDER BY "EmployeeUserId" LIMIT 1001
            """).ToListAsync(ct);
        if(rows.Count>1000)return Results.Conflict();
        var valid=(await Valid(db,brokerageId,null,ct)).ToHashSet();
        var canGrant=await Upstream(db,brokerageId,actor.UserId,ct) is not null;
        var eligible=await db.Database.SqlQuery<Guid>($"""
            SELECT s."UserId" AS "Value" FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE s."BrokerageId"={brokerageId} AND s."IsActive" AND s."Role" IN ('viewer','operations')
              AND p."Category"='brokerage-staff' AND p."BrokerageId"={brokerageId} AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
              AND p."State"='created' AND p."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
              AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=u."Id" AND x."IsActive" AND x."BrokerageId"<>{brokerageId})
            LIMIT 1001
            """).ToListAsync(ct);
        if(eligible.Count>1000)return Results.Conflict();
        return Results.Ok(new{brokerageId,canGrant,eligibleUserIds=eligible,items=rows.Select(x=>new{userId=x.EmployeeUserId,granted=valid.Contains(x.EmployeeUserId)})});
    }

    private static async Task<IResult> Mutate(Guid b,Guid u,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,
        CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration config,TimeProvider time,bool revoke,CancellationToken ct)
    {
        Private(http);if(!Enabled(config))return Results.NotFound();
        if(await Manager(principal,users,ct) is not {} actor)return Results.Forbid();
        if(b==Guid.Empty||u==Guid.Empty||u==actor.UserId||http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedBrokerageManagerAsync(b,actor,ct))return Results.NotFound();
        var prior=await db.Database.SqlQuery<ActiveGrant>($"""
            SELECT "Id","EmployeeUserId","ManagerUserId" FROM brokerage_employee_agreement_grants
            WHERE "BrokerageId"={b} AND "EmployeeUserId"={u} AND "RevokedAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        var now=time.GetUtcNow();
        if(revoke){
            if(prior is null)return Results.NoContent();
            if(await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE brokerage_employee_agreement_grants SET "RevokedBy"={actor.UserId},"RevokedAtUtc"={now} WHERE "Id"={prior.Id} AND "RevokedAtUtc" IS NULL
                """,ct)!=1)return Results.Conflict();
        }else{
            var upstream=await Upstream(db,b,actor.UserId,ct);if(upstream is null)return Results.Forbid();
            var target=await Employee(db,b,u,ct);if(target is null)return Results.NotFound();
            if(prior is not null){
                if((await Valid(db,b,u,ct)).Count==1)return prior.ManagerUserId==actor.UserId?Results.NoContent():Results.Conflict();
                // Stale authorization is closed explicitly before a replacement.
                if(await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE brokerage_employee_agreement_grants SET "RevokedBy"={actor.UserId},"RevokedAtUtc"={now} WHERE "Id"={prior.Id} AND "RevokedAtUtc" IS NULL
                    """,ct)!=1)return Results.Conflict();
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO brokerage_employee_agreement_grants ("Id","BrokerageId","EmployeeUserId","EmployeeSubject","EmployeeMembershipUpdatedAtUtc","ManagerUserId","ManagerSubject","ManagerMembershipUpdatedAtUtc","UpstreamAuthorizedAtUtc","AuthorizedAtUtc")
                VALUES ({Guid.NewGuid()},{b},{u},{target.Subject},{target.MembershipUpdatedAtUtc},{actor.UserId},{upstream.Subject},{upstream.MembershipUpdatedAtUtc},{upstream.AuthorizedAtUtc},{now})
                """,ct);
        }
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokerageStaff",AggregateId=b,ActorId=$"user:{actor.UserId:D}",
            Action=revoke?"brokerage_employee_agreement_revoked":"brokerage_employee_agreement_granted",Reason=$"target:{u:D}",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }

    private static async Task<IResult> ReadAgreements(Guid brokerageId,int? page,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!Enabled(config))return Results.NotFound();
        if(!BrokerageEmployeePortalEndpoints.Principal(principal,out var subject,out var mobile)||await users.FindInternalUserIdAsync(subject.ToString("D"),ct) is not {} employee)return Results.Forbid();
        var number=page??1;if(brokerageId==Guid.Empty||number<1||number>10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={brokerageId} AND "IsActive" FOR SHARE""").SingleOrDefaultAsync(ct)==Guid.Empty)return Results.NotFound();
        var own=await BrokerageEmployeePortalEndpoints.Rows(db,subject,mobile,brokerageId,0,2,ct);
        if(own.Count!=1)return Results.NotFound();
        if(!await IsGranted(config,db,brokerageId,employee,ct))return Results.Forbid();
        const int size=25;
        var rows=await db.Database.SqlQuery<BrokeragePortalEndpoints.AgreementRow>($"""
            SELECT "Id" AS "AgreementId","ContractReference","RatePercent"::text AS "RatePercent","StartsOn","EndsOn"
            FROM partner_revenue_agreements WHERE "BrokerageId"={brokerageId} AND "BankDirectoryId" IS NULL
            ORDER BY "StartsOn" DESC,"Id" LIMIT {size+1} OFFSET {(number-1)*size}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{brokerageId,name=own[0].Name,page=number,hasMore=rows.Count>size,items=rows.Take(size)});
    }
}
