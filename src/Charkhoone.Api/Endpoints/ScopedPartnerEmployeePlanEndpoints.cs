using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static partial class ScopedPartnerEmployeeEndpoints
{
    private static void MapPlanAccess(RouteGroupBuilder route,CentralPartnerKind kind)
    {
        route.MapGet("/{partnerId:guid}/staff-nominations/employee-plan-access",(Guid partnerId,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,CancellationToken ct)=>PlanGrantList(kind,partnerId,h,p,users,db,provisioning,c,ct));
        route.MapPut("/{partnerId:guid}/staff-nominations/{nominationId:guid}/plan-access",(Guid partnerId,Guid nominationId,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,TimeProvider time,CancellationToken ct)=>ChangePlanGrant(kind,partnerId,nominationId,h,p,users,db,provisioning,c,time,false,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/{partnerId:guid}/staff-nominations/{nominationId:guid}/plan-access/revoke",(Guid partnerId,Guid nominationId,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,TimeProvider time,CancellationToken ct)=>ChangePlanGrant(kind,partnerId,nominationId,h,p,users,db,provisioning,c,time,true,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/{partnerId:guid}/employee-plans",(Guid partnerId,int? page,HttpContext h,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration c,CancellationToken ct)=>ReadPlans(kind,partnerId,page,h,p,db,c,ct));
    }
    private static bool PlansEnabled(CentralPartnerKind kind,IConfiguration c)=>Enabled(kind,c)&&
        c.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled")&&c.GetValue<bool>("CentralPartnerDirectory:StaffDelegationsEnabled")&&
        c.GetValue<bool>("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled")&&c.GetValue<bool>("PartnerStaff:"+kind+"EmployeePlanReadEnabled")&&
        (kind==CentralPartnerKind.Bank?c.GetValue<bool>("BankReadSummary:RuntimeEnabled")&&c.GetValue<bool>("BankPlanAuthoring:RuntimeEnabled"):c.GetValue<bool>("OrganizationPanel:ReadEnabled"));
    private sealed class PlanAuthority
    {
        public Guid NominationId{get;set;}public Guid ProvisioningId{get;set;}public Guid Subject{get;set;}
        public DateTimeOffset DelegationAtUtc{get;set;}public DateTimeOffset ReadAtUtc{get;set;}public DateTimeOffset? PlanAtUtc{get;set;}
    }
    private static Task<PlanAuthority?> UpstreamPlanAuthority(CharkhooneDbContext db,CentralPartnerKind kind,Guid partner,StaffDelegationActor actor,CancellationToken ct)=>
        db.Database.SqlQuery<PlanAuthority>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT n."Id" AS "NominationId",p."Id" AS "ProvisioningId",p."Subject",d."AuthorizedAtUtc" AS "DelegationAtUtc",s."AuthorizedAtUtc" AS "ReadAtUtc",g."AuthorizedAtUtc" AS "PlanAtUtc"
            FROM central_bank_directory b JOIN central_bank_manager_nominations n ON n."PartnerId"=b."Id"
            JOIN users u ON u."Id"=n."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            JOIN central_bank_staff_delegations d ON d."NominationId"=n."Id" JOIN central_bank_read_summary_grants s ON s."NominationId"=n."Id" AND s."Capability"='summary'
            JOIN central_bank_plan_authoring_grants g ON g."NominationId"=n."Id"
            WHERE b."Id"={partner} AND n."UserId"={actor.UserId} AND u."OidcSubject"={actor.Subject} AND n."CancelledAtUtc" IS NULL
              AND p."Category"='bank-manager' AND p."BankId"={partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={actor.VerifiedMobile}
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."Subject"=u."OidcSubject"
              AND s."RevokedAtUtc" IS NULL AND s."Subject"=u."OidcSubject" AND s."BankId"=b."BankId"
              AND g."RevokedAtUtc" IS NULL AND g."Subject"=u."OidcSubject" AND g."BankId"=b."BankId"
            """:(FormattableString)$"""
            SELECT n."Id" AS "NominationId",p."Id" AS "ProvisioningId",p."Subject",d."AuthorizedAtUtc" AS "DelegationAtUtc",g."AuthorizedAtUtc" AS "ReadAtUtc",NULL::timestamptz AS "PlanAtUtc"
            FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            JOIN central_organization_staff_delegations d ON d."NominationId"=n."Id" JOIN central_organization_read_grants g ON g."NominationId"=n."Id"
            WHERE n."PartnerId"={partner} AND n."UserId"={actor.UserId} AND u."OidcSubject"={actor.Subject} AND n."CancelledAtUtc" IS NULL
              AND p."Category"='organization-manager' AND p."OrganizationId"={partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={actor.VerifiedMobile}
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL AND g."Subject"=u."OidcSubject"
            """).SingleOrDefaultAsync(ct);

    private sealed class PlanGrantRow
    {public Guid Id{get;set;}public Guid EmployeeNominationId{get;set;}public Guid ManagerUserId{get;set;}public Guid EmployeeUserId{get;set;}}
    private static Task<List<PlanGrantRow>> ValidPlanGrants(CharkhooneDbContext db,CentralPartnerKind kind,Guid partner,Guid? subject,string? phone,CancellationToken ct)=>
        db.Database.SqlQuery<PlanGrantRow>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT x."Id",x."EmployeeNominationId",x."ManagerUserId",x."EmployeeUserId" FROM scoped_partner_employee_plan_grants x
            JOIN central_bank_directory b ON b."Id"=x."BankId"
            JOIN central_bank_staff_nominations e ON e."Id"=x."EmployeeNominationId" AND e."PartnerId"=b."Id" AND e."UserId"=x."EmployeeUserId"
            JOIN users eu ON eu."Id"=e."UserId" JOIN central_account_provisioning ep ON ep."Id"=x."EmployeeProvisioningId" AND ep."Subject"=x."EmployeeSubject" AND ep."Subject"::text=eu."OidcSubject"
            JOIN scoped_partner_employee_role_issuances r ON r."ProvisioningId"=ep."Id" AND r."BankId"=b."Id" AND r."OrganizationId" IS NULL AND r."EmployeeUserId"=e."UserId" AND r."Subject"=ep."Subject" AND r."State"='assigned'
            JOIN central_bank_manager_nominations n ON n."Id"=x."ManagerNominationId" AND n."PartnerId"=b."Id" AND n."UserId"=x."ManagerUserId"
            JOIN users mu ON mu."Id"=n."UserId" JOIN central_account_provisioning mp ON mp."Id"=x."ManagerProvisioningId" AND mp."Subject"=x."ManagerSubject" AND mp."Subject"::text=mu."OidcSubject"
            JOIN central_bank_staff_delegations d ON d."NominationId"=n."Id"
            JOIN central_bank_read_summary_grants s ON s."NominationId"=n."Id" AND s."Capability"='summary'
            JOIN central_bank_plan_authoring_grants g ON g."NominationId"=n."Id"
            WHERE b."Id"={partner} AND x."RevokedAtUtc" IS NULL AND e."CancelledAtUtc" IS NULL AND n."CancelledAtUtc" IS NULL
              AND ep."Category"='bank-staff' AND ep."BankId"=b."Id" AND ep."OrganizationId" IS NULL AND ep."BrokerageId" IS NULL AND ep."State"='created' AND ep."ActivationState"='activated'
              AND mp."Category"='bank-manager' AND mp."BankId"=b."Id" AND mp."OrganizationId" IS NULL AND mp."BrokerageId" IS NULL AND mp."State"='created' AND mp."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=ep."Subject" AND p."Id"<>ep."Id")
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=mp."Subject" AND p."Id"<>mp."Id")
              AND ({subject}::uuid IS NULL OR ep."Subject"={subject}) AND ({phone}::text IS NULL OR ep."ExpectedMobile"={phone})
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."AuthorizedAtUtc"=x."DelegationAtUtc" AND d."Subject"=mu."OidcSubject"
              AND s."RevokedAtUtc" IS NULL AND s."AuthorizedAtUtc"=x."ReadAtUtc" AND s."Subject"=mu."OidcSubject" AND s."BankId"=b."BankId"
              AND g."RevokedAtUtc" IS NULL AND g."AuthorizedAtUtc"=x."PlanAtUtc" AND g."Subject"=mu."OidcSubject" AND g."BankId"=b."BankId"
            LIMIT 1001
            """:(FormattableString)$"""
            SELECT x."Id",x."EmployeeNominationId",x."ManagerUserId",x."EmployeeUserId" FROM scoped_partner_employee_plan_grants x
            JOIN central_organization_staff_nominations e ON e."Id"=x."EmployeeNominationId" AND e."PartnerId"=x."OrganizationId" AND e."UserId"=x."EmployeeUserId"
            JOIN users eu ON eu."Id"=e."UserId" JOIN central_account_provisioning ep ON ep."Id"=x."EmployeeProvisioningId" AND ep."Subject"=x."EmployeeSubject" AND ep."Subject"::text=eu."OidcSubject"
            JOIN scoped_partner_employee_role_issuances r ON r."ProvisioningId"=ep."Id" AND r."OrganizationId"=x."OrganizationId" AND r."BankId" IS NULL AND r."EmployeeUserId"=e."UserId" AND r."Subject"=ep."Subject" AND r."State"='assigned'
            JOIN central_organization_manager_nominations n ON n."Id"=x."ManagerNominationId" AND n."PartnerId"=x."OrganizationId" AND n."UserId"=x."ManagerUserId"
            JOIN users mu ON mu."Id"=n."UserId" JOIN central_account_provisioning mp ON mp."Id"=x."ManagerProvisioningId" AND mp."Subject"=x."ManagerSubject" AND mp."Subject"::text=mu."OidcSubject"
            JOIN central_organization_staff_delegations d ON d."NominationId"=n."Id" JOIN central_organization_read_grants g ON g."NominationId"=n."Id"
            WHERE x."OrganizationId"={partner} AND x."RevokedAtUtc" IS NULL AND e."CancelledAtUtc" IS NULL AND n."CancelledAtUtc" IS NULL
              AND ep."Category"='organization-staff' AND ep."OrganizationId"={partner} AND ep."BankId" IS NULL AND ep."BrokerageId" IS NULL AND ep."State"='created' AND ep."ActivationState"='activated'
              AND mp."Category"='organization-manager' AND mp."OrganizationId"={partner} AND mp."BankId" IS NULL AND mp."BrokerageId" IS NULL AND mp."State"='created' AND mp."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=ep."Subject" AND p."Id"<>ep."Id")
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=mp."Subject" AND p."Id"<>mp."Id")
              AND ({subject}::uuid IS NULL OR ep."Subject"={subject}) AND ({phone}::text IS NULL OR ep."ExpectedMobile"={phone})
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."AuthorizedAtUtc"=x."DelegationAtUtc" AND d."Subject"=mu."OidcSubject"
              AND g."RevokedAtUtc" IS NULL AND g."AuthorizedAtUtc"=x."ReadAtUtc" AND g."Subject"=mu."OidcSubject"
            LIMIT 1001
            """).ToListAsync(ct);
    private static async Task<IResult> PlanGrantList(CentralPartnerKind kind,Guid partner,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,CancellationToken ct)
    {
        h.Response.Headers.CacheControl="private, no-store";
        if(!PlansEnabled(kind,c))return Results.NotFound();
        if(await Manager(kind,p,users,ct) is not {} actor)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct))return Results.NotFound();
        var rows=await ValidPlanGrants(db,kind,partner,null,null,ct);
        return rows.Count>1000?Results.Conflict():Results.Ok(new{partnerId=partner,canGrant=await UpstreamPlanAuthority(db,kind,partner,actor,ct)is not null,grantedNominationIds=rows.Select(x=>x.EmployeeNominationId)});
    }
    private static async Task<IResult> ChangePlanGrant(CentralPartnerKind kind,Guid partner,Guid nomination,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,TimeProvider time,bool revoke,CancellationToken ct)
    {
        h.Response.Headers.CacheControl="private, no-store";
        if(!PlansEnabled(kind,c))return Results.NotFound();
        if(await Manager(kind,p,users,ct) is not {} actor)return Results.Forbid();
        if(partner==Guid.Empty||nomination==Guid.Empty||h.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct))return Results.NotFound();
        Guid? bank=kind==CentralPartnerKind.Bank?partner:null,org=kind==CentralPartnerKind.Organization?partner:null;
        var prior=await db.Database.SqlQuery<PlanGrantRow>($"""
            SELECT "Id","EmployeeNominationId","ManagerUserId","EmployeeUserId" FROM scoped_partner_employee_plan_grants WHERE "BankId" IS NOT DISTINCT FROM {bank} AND "OrganizationId" IS NOT DISTINCT FROM {org}
               AND "EmployeeNominationId"={nomination} AND "RevokedAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        var now=time.GetUtcNow();
        if(revoke&&prior is null)return Results.NoContent();
        if(!revoke)
        {
            var a=await UpstreamPlanAuthority(db,kind,partner,actor,ct);
            if(a is null)return Results.Forbid();
            var e=await CurrentTarget(db,kind,partner,nomination,ct);
            if(e is null||e.UserId==actor.UserId||!await db.Database.SqlQuery<bool>($"""
                 SELECT EXISTS(SELECT 1 FROM scoped_partner_employee_role_issuances WHERE "ProvisioningId"={e.ProvisioningId} AND "BankId" IS NOT DISTINCT FROM {bank} AND "OrganizationId" IS NOT DISTINCT FROM {org} AND "EmployeeUserId"={e.UserId} AND "Subject"={e.Subject} AND "State"='assigned') AS "Value"
                 """).SingleAsync(ct))return Results.NotFound();
            if(prior is not null&&(await ValidPlanGrants(db,kind,partner,e.Subject,e.ExpectedMobile,ct)).Any(x=>x.Id==prior.Id))return Results.NoContent();
            if(prior is not null&&await ClosePlanGrant(db,prior.Id,actor.UserId,now,ct)!=1)return Results.Conflict();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO scoped_partner_employee_plan_grants ("Id","BankId","OrganizationId","EmployeeNominationId","EmployeeProvisioningId","EmployeeSubject","EmployeeUserId","ManagerNominationId","ManagerProvisioningId","ManagerSubject","ManagerUserId","DelegationAtUtc","ReadAtUtc","PlanAtUtc","AuthorizedAtUtc")
                VALUES ({Guid.NewGuid()},{bank},{org},{nomination},{e.ProvisioningId},{e.Subject},{e.UserId},{a.NominationId},{a.ProvisioningId},{a.Subject},{actor.UserId},{a.DelegationAtUtc},{a.ReadAtUtc},{a.PlanAtUtc},{now})
                """,ct);
            Audit(db,kind,partner,actor.UserId,e.UserId,"partner_employee_plans_granted",now);
        }else{
            if(await ClosePlanGrant(db,prior!.Id,actor.UserId,now,ct)!=1)return Results.Conflict();
            Audit(db,kind,partner,actor.UserId,prior!.EmployeeUserId,"partner_employee_plans_revoked",now);
        }
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static Task<int> ClosePlanGrant(CharkhooneDbContext db,Guid id,Guid manager,DateTimeOffset now,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"""
        UPDATE scoped_partner_employee_plan_grants SET "RevokedBy"={manager},"RevokedAtUtc"={now} WHERE "Id"={id} AND "RevokedAtUtc" IS NULL
        """,ct);
    private sealed class EmployeePlanRow{public Guid Id{get;set;}public string Title{get;set;}="";public string Version{get;set;}="";public string BankName{get;set;}="";public int TermMonths{get;set;}public string InterestTerms{get;set;}="";}
    private static async Task<IResult> ReadPlans(CentralPartnerKind kind,Guid partner,int? page,HttpContext h,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration c,CancellationToken ct)
    {
        h.Response.Headers.CacheControl="private, no-store";
        if(!PlansEnabled(kind,c))return Results.NotFound();
        if(!Principal(kind,p,out var subject,out var mobile))return Results.Forbid();
        var number=page??1;if(number<1||number>10000||partner==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var own=await Rows(db,kind,subject,mobile,partner,0,2,ct);
        if(own.Count!=1)return Results.NotFound();
        if((await ValidPlanGrants(db,kind,partner,subject,mobile,ct)).Count!=1)return Results.Forbid();
        var offset=(number-1)*25;
        var rows=await db.Database.SqlQuery<EmployeePlanRow>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT v."Id",v."Title",v."Version",b."Name" AS "BankName",v."TermMonths",v."InterestTerms"
            FROM bank_loan_plan_versions v JOIN central_bank_directory b ON b."BankId"=v."BankId"
            WHERE b."Id"={partner} AND v."Status"='Published' ORDER BY v."Id" LIMIT 26 OFFSET {offset}
            """:(FormattableString)$"""
            SELECT v."Id",v."Title",v."Version",b."Name" AS "BankName",v."TermMonths",v."InterestTerms"
            FROM bank_loan_plan_organizations a JOIN bank_loan_plan_versions v ON v."Id"=a."PlanVersionId"
            JOIN central_bank_directory b ON b."BankId"=v."BankId" WHERE a."OrganizationId"={partner} AND v."Scope"='Organizational' AND v."Status"='Published' ORDER BY v."Id" LIMIT 26 OFFSET {offset}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{partnerId=partner,name=own[0].Name,page=number,hasMore=rows.Count>25,items=rows.Take(25)});
    }
}
