using System.Security.Claims;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Fixed provider role issuance for one exact activated local brokerage employee.
// No caller supplies a provider subject, role name, client ID or account payload.
internal static class BrokerageEmployeeRoleEndpoints
{
    internal static void Map(RouteGroupBuilder route)
    {
        route.MapGet("/{brokerageId:guid}/staff/employee-role-status",List);
        route.MapPost("/{brokerageId:guid}/staff/{employeeId:guid}/issuer-role",Issue).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }
    private static bool Enabled(IConfiguration c)=>BrokerageEmployeePortalEndpoints.Enabled(c)&&
        c.GetValue<bool>("CentralAccountProvisioning:Enabled")&&c.GetValue<bool>("CentralAccountProvisioning:PartnerStaffEnabled")&&
        c.GetValue<bool>("CentralAccountProvisioning:BrokerageStaffPreparationEnabled")&&c.GetValue<bool>("CentralAccountProvisioning:ActivationEnabled")&&
        c.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled")&&c.GetValue<bool>("KeycloakAdmin:BrokerageEmployeeRoleIssuanceEnabled");
    private sealed class Target
    {
        public Guid ProvisioningId {get;set;}
        public Guid Subject {get;set;}
        public Guid UserId {get;set;}
        public string ExpectedMobile {get;set;}="";
        public string UsernameHash {get;set;}="";
    }
    private sealed class StateRow
    {
        public Guid UserId {get;set;}
        public string? State {get;set;}
    }

    private static Task<Target?> CurrentTarget(CharkhooneDbContext db,Guid b,Guid u,CancellationToken ct)=>
        db.Database.SqlQuery<Target>($"""
            SELECT p."Id" AS "ProvisioningId",p."Subject",s."UserId",p."ExpectedMobile",p."UsernameHash"
            FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject" JOIN brokerage_partners b ON b."Id"=s."BrokerageId"
            WHERE s."BrokerageId"={b} AND s."UserId"={u} AND b."IsActive" AND s."IsActive" AND s."Role" IN ('viewer','operations')
              AND p."Category"='brokerage-staff' AND p."BrokerageId"={b} AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
              AND p."State"='created' AND p."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
              AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=s."UserId" AND x."IsActive" AND x."BrokerageId"<>{b})
            """).SingleOrDefaultAsync(ct);

    private static bool Same(Target? a,Target b)=>a is not null&&a.ProvisioningId==b.ProvisioningId&&a.Subject==b.Subject&&
        a.UserId==b.UserId&&a.ExpectedMobile==b.ExpectedMobile&&a.UsernameHash==b.UsernameHash;
    private static async Task<Target?> ReadTarget(CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,Guid b,Guid u,StaffDelegationActor actor,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedBrokerageManagerAsync(b,actor,ct))return null;
        return await CurrentTarget(db,b,u,ct);
    }
    private static async Task<IResult> List(Guid brokerageId,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,
        CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration config,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(await BrokerageEmployeeAgreementEndpoints.Manager(principal,users,ct) is not {} actor)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedBrokerageManagerAsync(brokerageId,actor,ct))return Results.NotFound();
        var rows=await db.Database.SqlQuery<StateRow>($"""
            SELECT s."UserId",r."State" FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            LEFT JOIN brokerage_employee_role_issuances r ON r."ProvisioningId"=p."Id" AND r."BrokerageId"=s."BrokerageId" AND r."EmployeeUserId"=s."UserId" AND r."Subject"=p."Subject"
            WHERE s."BrokerageId"={brokerageId} AND s."IsActive" AND s."Role" IN ('viewer','operations')
              AND p."Category"='brokerage-staff' AND p."BrokerageId"={brokerageId} AND p."State"='created' AND p."ActivationState"='activated'
              AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
              AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=s."UserId" AND x."IsActive" AND x."BrokerageId"<>{brokerageId})
            ORDER BY s."UserId" LIMIT 1001
            """).ToListAsync(ct);
        if(rows.Count>1000)return Results.Conflict();
        return Results.Ok(new{brokerageId,items=rows});
    }

    private static async Task<IResult> Issue(Guid brokerageId,Guid employeeId,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,
        CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(await BrokerageEmployeeAgreementEndpoints.Manager(principal,users,ct) is not {} actor)return Results.Forbid();
        if(brokerageId==Guid.Empty||employeeId==Guid.Empty||employeeId==actor.UserId||http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        var target=await ReadTarget(db,provisioning,brokerageId,employeeId,actor,ct);
        if(target is null)return Results.NotFound();
        var registry=http.RequestServices.GetService<PostgresVerifiedMobileRegistry>();
        var issuer=http.RequestServices.GetService<OtpIssuerBridgeOptions>();
        if(registry is null||issuer is null||!Uri.TryCreate(config["KeycloakAdmin:BaseUrl"],UriKind.Absolute,out var adminBase)||
            !Uri.TryCreate(issuer.Authority,UriKind.Absolute,out var authority)||
            (adminBase.Scheme==Uri.UriSchemeHttps&&adminBase.GetLeftPart(UriPartial.Authority)!=authority.GetLeftPart(UriPartial.Authority))||
            !string.Equals(config["KeycloakAdmin:Realm"]?.Trim(),issuer.Realm,StringComparison.Ordinal)||
            !string.Equals(config["Authentication:Authority"]?.Trim().TrimEnd('/'),issuer.Authority,StringComparison.Ordinal))return Results.StatusCode(503);
        async Task<bool> Verified(CancellationToken token)=>await registry.HasConfirmedStaffPasswordAsync(issuer.Realm,target.ExpectedMobile,target.Subject.ToString("D"),token);
        if(!await Verified(ct))return Results.Conflict();
        var observed=await provider.ReadBrokerageEmployeeRoleAsync(target.Subject.ToString("D"),target.UsernameHash,ct);
        if(observed==KeycloakBrokerageEmployeeRoleState.Blocked)return Results.Conflict();
        if(observed==KeycloakBrokerageEmployeeRoleState.Unavailable)return Results.StatusCode(503);
        if(observed==KeycloakBrokerageEmployeeRoleState.Assigned){
            // Exact current provider evidence may reconcile a prior pending/unknown
            // attempt or document an independently assigned role without a write.
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            if(!await provisioning.RequireCurrentScopedBrokerageManagerAsync(brokerageId,actor,ct)||
                !Same(await CurrentTarget(db,brokerageId,employeeId,ct),target)||!await Verified(ct))return Results.NotFound();
            var now=time.GetUtcNow();
            var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO brokerage_employee_role_issuances ("ProvisioningId","BrokerageId","EmployeeUserId","Subject","RequestedBy","RequestedAtUtc","UpdatedAtUtc","State")
                VALUES ({target.ProvisioningId},{brokerageId},{employeeId},{target.Subject},{actor.UserId},{now},{now},'assigned')
                ON CONFLICT ("ProvisioningId") DO UPDATE SET "State"='assigned',"UpdatedAtUtc"={now}
                    WHERE brokerage_employee_role_issuances."BrokerageId"={brokerageId} AND brokerage_employee_role_issuances."EmployeeUserId"={employeeId}
                      AND brokerage_employee_role_issuances."Subject"={target.Subject} AND brokerage_employee_role_issuances."State"<>'assigned'
                """,ct);
            if(changed==1)Audit(db,brokerageId,actor.UserId,employeeId,"brokerage_employee_role_observed",now);
            else if(!await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM brokerage_employee_role_issuances WHERE "ProvisioningId"={target.ProvisioningId} AND
                    "BrokerageId"={brokerageId} AND "EmployeeUserId"={employeeId} AND "Subject"={target.Subject} AND "State"='assigned') AS "Value"
                """).SingleAsync(ct))return Results.Conflict();
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
        }
        // Only a previously unclaimed exact subject can issue a provider write.
        // Any earlier pending/unknown/assigned receipt now requires query-only reconciliation.
        await using(var tx=await db.Database.BeginTransactionAsync(ct)){
            if(!await provisioning.RequireCurrentScopedBrokerageManagerAsync(brokerageId,actor,ct)||
                !Same(await CurrentTarget(db,brokerageId,employeeId,ct),target)||!await Verified(ct))return Results.NotFound();
            var now=time.GetUtcNow();
            if(await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO brokerage_employee_role_issuances ("ProvisioningId","BrokerageId","EmployeeUserId","Subject","RequestedBy","RequestedAtUtc","UpdatedAtUtc","State")
                VALUES ({target.ProvisioningId},{brokerageId},{employeeId},{target.Subject},{actor.UserId},{now},{now},'pending') ON CONFLICT DO NOTHING
                """,ct)!=1)return Results.Conflict();
            Audit(db,brokerageId,actor.UserId,employeeId,"brokerage_employee_role_admitted",now);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        }
        var state=KeycloakBrokerageEmployeeRoleState.Unavailable;
        try{
            state=await provider.AssignBrokerageEmployeeRoleAsync(target.Subject.ToString("D"),target.UsernameHash,
                async token=>Same(await ReadTarget(db,provisioning,brokerageId,employeeId,actor,token),target)&&await Verified(token),ct);
        }catch(OperationCanceledException){}
        // Unknown/failed anywhere after durable admission is never resent automatically.
        // A provider role alone cannot confer access after local revocation.
        var confirmed=false;
        try{
            confirmed=state==KeycloakBrokerageEmployeeRoleState.Assigned&&
                Same(await ReadTarget(db,provisioning,brokerageId,employeeId,actor,CancellationToken.None),target)&&await Verified(CancellationToken.None);
        }catch(InvalidOperationException){}
        var final=confirmed?"assigned":"unknown";var completed=time.GetUtcNow();
        await using(var tx=await db.Database.BeginTransactionAsync(CancellationToken.None)){
            var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE brokerage_employee_role_issuances SET "State"={final},"UpdatedAtUtc"={completed}
                WHERE "ProvisioningId"={target.ProvisioningId} AND "BrokerageId"={brokerageId} AND "EmployeeUserId"={employeeId} AND "Subject"={target.Subject}
                    AND "RequestedBy"={actor.UserId} AND "State"='pending'
                """,CancellationToken.None);
            // A concurrent exact-positive observation may already have reconciled
            // the pending issuance; never overwrite it with an uncertain result.
            if(changed==1){Audit(db,brokerageId,actor.UserId,employeeId,confirmed?"brokerage_employee_role_confirmed":"brokerage_employee_role_unknown",completed);await db.SaveChangesAsync(CancellationToken.None);}
            else if(changed!=0)return Results.Conflict();
            await tx.CommitAsync(CancellationToken.None);
        }
        return confirmed?Results.NoContent():Results.StatusCode(503);
    }
    private static void Audit(CharkhooneDbContext db,Guid b,Guid manager,Guid employee,string action,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokerageStaff",AggregateId=b,ActorId=$"user:{manager:D}",Action=action,
            Reason=$"target:{employee:D}",OccurredAtUtc=now});
}
