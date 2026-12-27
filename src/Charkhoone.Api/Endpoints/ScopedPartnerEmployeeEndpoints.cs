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

// Distinct signed bank/organization employee roles. Never accept manager-role
// claims as employee authority or allow a local staff nomination to become a manager.
internal static partial class ScopedPartnerEmployeeEndpoints
{
    internal static void Map(RouteGroupBuilder route,CentralPartnerKind kind)
    {
        MapPlanAccess(route,kind);
        route.MapGet("/employee-own",(int? page,HttpContext http,ClaimsPrincipal principal,CharkhooneDbContext db,IConfiguration config,CancellationToken ct)=>
            ListOwn(kind,page,http,principal,db,config,ct));
        route.MapGet("/{partnerId:guid}/employee-overview",(Guid partnerId,HttpContext http,ClaimsPrincipal principal,CharkhooneDbContext db,IConfiguration config,CancellationToken ct)=>
            ReadOwn(kind,partnerId,http,principal,db,config,ct));
        route.MapGet("/{partnerId:guid}/staff-nominations/employee-role-status",(Guid partnerId,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration config,CancellationToken ct)=>
            ListRoleStatus(kind,partnerId,http,principal,users,db,provisioning,config,ct));
        route.MapPost("/{partnerId:guid}/staff-nominations/{nominationId:guid}/issuer-role",(Guid partnerId,Guid nominationId,HttpContext http,ClaimsPrincipal principal,
            IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            IssueRole(kind,partnerId,nominationId,http,principal,users,db,provisioning,provider,config,time,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private static string EmployeeRole(CentralPartnerKind kind)=>kind==CentralPartnerKind.Bank?"bank-staff-employee":"organization-staff-employee";
    private static KeycloakEmployeeRoleKind ProviderKind(CentralPartnerKind kind)=>kind==CentralPartnerKind.Bank?KeycloakEmployeeRoleKind.Bank:KeycloakEmployeeRoleKind.Organization;
    private static bool Enabled(CentralPartnerKind kind,IConfiguration c)=>c.GetValue<bool>("CentralPartnerDirectory:"+(kind==CentralPartnerKind.Bank?"BanksEnabled":"OrganizationsEnabled"))&&
        c.GetValue<bool>("CentralPartnerDirectory:StaffNominationsEnabled")&&c.GetValue<bool>("CentralAccountProvisioning:Enabled")&&
        c.GetValue<bool>("CentralAccountProvisioning:PartnerStaffEnabled")&&c.GetValue<bool>("PartnerStaff:"+kind+"EmployeePortalEnabled")&&
        c.GetValue<bool>("IdentityOtp:"+kind+"EmployeePhoneClaimsEnabled");
    private static bool RoleEnabled(CentralPartnerKind kind,IConfiguration c)=>Enabled(kind,c)&&CentralAccountProvisioningEndpoints.PartnerStaffReady(kind,c)&&
        c.GetValue<bool>("CentralAccountProvisioning:DelegatedStaffLifecycleEnabled")&&
        PartnerStaffDelegationEndpoints.Enabled(kind,c)&&c.GetValue<bool>("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled")&&
        c.GetValue<bool>("KeycloakAdmin:"+kind+"EmployeeRoleIssuanceEnabled");
    private static bool Principal(CentralPartnerKind kind,ClaimsPrincipal p,out Guid subject,out string mobile)
    {
        subject=Guid.Empty;mobile="";
        if(p.Identity?.IsAuthenticated!=true||p.FindAll("charkhoone_roles").Count()!=1||!p.HasClaim("charkhoone_roles",EmployeeRole(kind))||
            p.FindAll("sub").Count()!=1||p.FindAll("phone_number").Count()!=1||p.FindAll("phone_number_verified").Count()!=1||
            !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            !Guid.TryParseExact(p.FindFirstValue("sub"),"D",out subject)||subject==Guid.Empty||p.FindFirstValue("sub")!=subject.ToString("D")||
            p.FindFirstValue("phone_number") is not {} phone||phone.Length!=11||!phone.StartsWith("09",StringComparison.Ordinal)||!phone.All(char.IsAsciiDigit))return false;
        mobile=phone;return true;
    }
    private sealed class OwnRow {public Guid PartnerId{get;set;}public string Name{get;set;}="";}
    private static Task<List<OwnRow>> Rows(CharkhooneDbContext db,CentralPartnerKind kind,Guid subject,string mobile,Guid? partner,int offset,int size,CancellationToken ct)=>
        db.Database.SqlQuery<OwnRow>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT b."Id" AS "PartnerId",b."Name" FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
            JOIN central_bank_staff_nominations n ON n."UserId"=u."Id" AND n."PartnerId"=p."BankId" JOIN central_bank_directory b ON b."Id"=n."PartnerId"
            WHERE p."Subject"={subject} AND p."ExpectedMobile"={mobile} AND p."Category"='bank-staff' AND p."State"='created' AND p."ActivationState"='activated'
              AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL AND n."CancelledAtUtc" IS NULL AND ({partner}::uuid IS NULL OR b."Id"={partner})
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            ORDER BY b."Id" LIMIT {size} OFFSET {offset}
            """:(FormattableString)$"""
            SELECT o."Id" AS "PartnerId",o."Name" FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
            JOIN central_organization_staff_nominations n ON n."UserId"=u."Id" AND n."PartnerId"=p."OrganizationId" JOIN central_organization_directory o ON o."Id"=n."PartnerId"
            WHERE p."Subject"={subject} AND p."ExpectedMobile"={mobile} AND p."Category"='organization-staff' AND p."State"='created' AND p."ActivationState"='activated'
              AND p."BankId" IS NULL AND p."BrokerageId" IS NULL AND n."CancelledAtUtc" IS NULL AND ({partner}::uuid IS NULL OR o."Id"={partner})
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            ORDER BY o."Id" LIMIT {size} OFFSET {offset}
            """).ToListAsync(ct);
    private static async Task<IResult> ListOwn(CentralPartnerKind kind,int? page,HttpContext http,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration c,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(kind,c))return Results.NotFound();
        if(!Principal(kind,p,out var subject,out var mobile))return Results.Forbid();
        var number=page??1;if(number<1||number>10000)return Results.BadRequest();
        const int size=25;var rows=await Rows(db,kind,subject,mobile,null,(number-1)*size,size+1,ct);
        return Results.Ok(new{page=number,hasMore=rows.Count>size,items=rows.Take(size)});
    }
    private static async Task<IResult> ReadOwn(CentralPartnerKind kind,Guid partner,HttpContext http,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration c,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(kind,c))return Results.NotFound();
        if(!Principal(kind,p,out var subject,out var mobile))return Results.Forbid();
        if(partner==Guid.Empty)return Results.BadRequest();
        var rows=await Rows(db,kind,subject,mobile,partner,0,2,ct);
        return rows.Count==1?Results.Ok(rows[0]):Results.NotFound();
    }

    private sealed class RoleTarget
    {
        public Guid ProvisioningId {get;set;}public Guid NominationId {get;set;}public Guid Subject{get;set;}public Guid UserId{get;set;}
        public string ExpectedMobile{get;set;}="";public string UsernameHash{get;set;}="";
    }
    private sealed class RoleStatus {public Guid NominationId{get;set;}public string? State{get;set;}}
    private static Task<RoleTarget?> CurrentTarget(CharkhooneDbContext db,CentralPartnerKind kind,Guid partner,Guid nomination,CancellationToken ct)=>
        db.Database.SqlQuery<RoleTarget>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT p."Id" AS "ProvisioningId",n."Id" AS "NominationId",p."Subject",n."UserId",p."ExpectedMobile",p."UsernameHash"
            FROM central_bank_staff_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE n."Id"={nomination} AND n."PartnerId"={partner} AND n."CancelledAtUtc" IS NULL AND p."Category"='bank-staff' AND p."BankId"={partner}
              AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            """:(FormattableString)$"""
            SELECT p."Id" AS "ProvisioningId",n."Id" AS "NominationId",p."Subject",n."UserId",p."ExpectedMobile",p."UsernameHash"
            FROM central_organization_staff_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE n."Id"={nomination} AND n."PartnerId"={partner} AND n."CancelledAtUtc" IS NULL AND p."Category"='organization-staff' AND p."OrganizationId"={partner}
              AND p."BankId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            """).SingleOrDefaultAsync(ct);
    private static bool Same(RoleTarget? a,RoleTarget b)=>a is not null&&a.ProvisioningId==b.ProvisioningId&&a.NominationId==b.NominationId&&a.Subject==b.Subject&&
        a.UserId==b.UserId&&a.ExpectedMobile==b.ExpectedMobile&&a.UsernameHash==b.UsernameHash;
    private static async Task<StaffDelegationActor?> Manager(CentralPartnerKind kind,ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)=>
        p.FindAll("charkhoone_roles").Count()==1?await CentralAccountProvisioningEndpoints.ScopedManagerActorAsync(kind,p,users,ct):null;
    private static async Task<RoleTarget?> ReadTarget(CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,CentralPartnerKind kind,Guid partner,Guid nomination,StaffDelegationActor actor,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct))return null;
        return await CurrentTarget(db,kind,partner,nomination,ct);
    }
    private static async Task<IResult> ListRoleStatus(CentralPartnerKind kind,Guid partner,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,
        CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!RoleEnabled(kind,c))return Results.NotFound();
        if(await Manager(kind,principal,users,ct) is not {} actor)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct))return Results.NotFound();
        var rows=await db.Database.SqlQuery<RoleStatus>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT n."Id" AS "NominationId",r."State" FROM central_bank_staff_nominations n JOIN users u ON u."Id"=n."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            LEFT JOIN scoped_partner_employee_role_issuances r ON r."ProvisioningId"=p."Id" AND r."BankId"={partner} AND r."OrganizationId" IS NULL AND r."EmployeeUserId"=n."UserId" AND r."Subject"=p."Subject"
            WHERE n."PartnerId"={partner} AND n."CancelledAtUtc" IS NULL AND p."Category"='bank-staff' AND p."BankId"={partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL
              AND p."State"='created' AND p."ActivationState"='activated' AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            ORDER BY n."Id" LIMIT 1001
            """:(FormattableString)$"""
            SELECT n."Id" AS "NominationId",r."State" FROM central_organization_staff_nominations n JOIN users u ON u."Id"=n."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            LEFT JOIN scoped_partner_employee_role_issuances r ON r."ProvisioningId"=p."Id" AND r."OrganizationId"={partner} AND r."BankId" IS NULL AND r."EmployeeUserId"=n."UserId" AND r."Subject"=p."Subject"
            WHERE n."PartnerId"={partner} AND n."CancelledAtUtc" IS NULL AND p."Category"='organization-staff' AND p."OrganizationId"={partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL
              AND p."State"='created' AND p."ActivationState"='activated' AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            ORDER BY n."Id" LIMIT 1001
            """).ToListAsync(ct);
        return rows.Count>1000?Results.Conflict():Results.Ok(new{partnerId=partner,items=rows});
    }

    private static async Task<IResult> IssueRole(CentralPartnerKind kind,Guid partner,Guid nomination,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,KeycloakAdminUsersClient provider,IConfiguration c,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!RoleEnabled(kind,c))return Results.NotFound();
        if(await Manager(kind,principal,users,ct) is not {} actor)return Results.Forbid();
        if(partner==Guid.Empty||nomination==Guid.Empty||http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        var target=await ReadTarget(db,provisioning,kind,partner,nomination,actor,ct);
        if(target is null||target.UserId==actor.UserId)return Results.NotFound();
        var registry=http.RequestServices.GetService<PostgresVerifiedMobileRegistry>();
        var issuer=http.RequestServices.GetService<OtpIssuerBridgeOptions>();
        if(registry is null||issuer is null||!Uri.TryCreate(c["KeycloakAdmin:BaseUrl"],UriKind.Absolute,out var adminBase)||
            !Uri.TryCreate(issuer.Authority,UriKind.Absolute,out var authority)||
            (adminBase.Scheme==Uri.UriSchemeHttps&&adminBase.GetLeftPart(UriPartial.Authority)!=authority.GetLeftPart(UriPartial.Authority))||
            !string.Equals(c["KeycloakAdmin:Realm"]?.Trim(),issuer.Realm,StringComparison.Ordinal)||
            !string.Equals(c["Authentication:Authority"]?.Trim().TrimEnd('/'),issuer.Authority,StringComparison.Ordinal))return Results.StatusCode(503);
        async Task<bool> Verified(CancellationToken token)=>await registry.HasConfirmedStaffPasswordAsync(issuer.Realm,target.ExpectedMobile,target.Subject.ToString("D"),token);
        if(!await Verified(ct))return Results.Conflict();
        var role=ProviderKind(kind);
        var observed=await provider.ReadScopedPartnerEmployeeRoleAsync(role,target.Subject.ToString("D"),target.UsernameHash,ct);
        if(observed==KeycloakBrokerageEmployeeRoleState.Blocked)return Results.Conflict();
        if(observed==KeycloakBrokerageEmployeeRoleState.Unavailable)return Results.StatusCode(503);
        Guid? bank=kind==CentralPartnerKind.Bank?partner:null,organization=kind==CentralPartnerKind.Organization?partner:null;
        if(observed==KeycloakBrokerageEmployeeRoleState.Assigned){
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct)||
                !Same(await CurrentTarget(db,kind,partner,nomination,ct),target)||!await Verified(ct))return Results.NotFound();
            var now=time.GetUtcNow();
            var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO scoped_partner_employee_role_issuances ("ProvisioningId","BankId","OrganizationId","EmployeeUserId","Subject","RequestedBy","RequestedAtUtc","UpdatedAtUtc","State")
                VALUES ({target.ProvisioningId},{bank},{organization},{target.UserId},{target.Subject},{actor.UserId},{now},{now},'assigned')
                ON CONFLICT ("ProvisioningId") DO UPDATE SET "State"='assigned',"UpdatedAtUtc"={now}
                    WHERE scoped_partner_employee_role_issuances."BankId" IS NOT DISTINCT FROM {bank}
                      AND scoped_partner_employee_role_issuances."OrganizationId" IS NOT DISTINCT FROM {organization}
                      AND scoped_partner_employee_role_issuances."EmployeeUserId"={target.UserId}
                      AND scoped_partner_employee_role_issuances."Subject"={target.Subject} AND scoped_partner_employee_role_issuances."State"<>'assigned'
                """,ct);
            if(changed==1)Audit(db,kind,partner,actor.UserId,target.UserId,"partner_employee_role_observed",now);
            else if(!await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM scoped_partner_employee_role_issuances WHERE "ProvisioningId"={target.ProvisioningId} AND "BankId" IS NOT DISTINCT FROM {bank}
                  AND "OrganizationId" IS NOT DISTINCT FROM {organization} AND "EmployeeUserId"={target.UserId} AND "Subject"={target.Subject} AND "State"='assigned') AS "Value"
                """).SingleAsync(ct))return Results.Conflict();
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
        }
        await using(var tx=await db.Database.BeginTransactionAsync(ct)){
            if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct)||
                !Same(await CurrentTarget(db,kind,partner,nomination,ct),target)||!await Verified(ct))return Results.NotFound();
            var now=time.GetUtcNow();
            if(await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO scoped_partner_employee_role_issuances ("ProvisioningId","BankId","OrganizationId","EmployeeUserId","Subject","RequestedBy","RequestedAtUtc","UpdatedAtUtc","State")
                VALUES ({target.ProvisioningId},{bank},{organization},{target.UserId},{target.Subject},{actor.UserId},{now},{now},'pending') ON CONFLICT DO NOTHING
                """,ct)!=1)return Results.Conflict();
            Audit(db,kind,partner,actor.UserId,target.UserId,"partner_employee_role_admitted",now);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        }
        var state=KeycloakBrokerageEmployeeRoleState.Unavailable;
        try{
            state=await provider.AssignScopedPartnerEmployeeRoleAsync(role,target.Subject.ToString("D"),target.UsernameHash,
                async token=>Same(await ReadTarget(db,provisioning,kind,partner,nomination,actor,token),target)&&await Verified(token),ct);
        }catch(OperationCanceledException){}
        var confirmed=false;
        try{
            confirmed=state==KeycloakBrokerageEmployeeRoleState.Assigned&&
                Same(await ReadTarget(db,provisioning,kind,partner,nomination,actor,CancellationToken.None),target)&&await Verified(CancellationToken.None);
        }catch(InvalidOperationException){}
        var final=confirmed?"assigned":"unknown";var completed=time.GetUtcNow();
        await using(var tx=await db.Database.BeginTransactionAsync(CancellationToken.None)){
            var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE scoped_partner_employee_role_issuances SET "State"={final},"UpdatedAtUtc"={completed}
                WHERE "ProvisioningId"={target.ProvisioningId} AND "BankId" IS NOT DISTINCT FROM {bank} AND "OrganizationId" IS NOT DISTINCT FROM {organization}
                  AND "EmployeeUserId"={target.UserId} AND "Subject"={target.Subject} AND "RequestedBy"={actor.UserId} AND "State"='pending'
                """,CancellationToken.None);
            if(changed==1){Audit(db,kind,partner,actor.UserId,target.UserId,confirmed?"partner_employee_role_confirmed":"partner_employee_role_unknown",completed);await db.SaveChangesAsync(CancellationToken.None);}
            else if(changed!=0)return Results.Conflict();
            await tx.CommitAsync(CancellationToken.None);
        }
        return confirmed?Results.NoContent():Results.StatusCode(503);
    }
    private static void Audit(CharkhooneDbContext db,CentralPartnerKind kind,Guid partner,Guid manager,Guid employee,string action,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType=kind+"Staff",AggregateId=partner,ActorId=$"user:{manager:D}",Action=action,
            Reason=$"target:{employee:D}",OccurredAtUtc=now});
}
