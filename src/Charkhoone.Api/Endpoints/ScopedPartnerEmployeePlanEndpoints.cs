using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Api.Identity;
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
        MapEmployeeReadCapability(route,kind,"plan","plans");
        if(kind==CentralPartnerKind.Bank)MapEmployeeReadCapability(route,kind,"request","requests");
        else if(kind==CentralPartnerKind.Organization){
            MapEmployeeReadCapability(route,kind,"case","cases");
            MapEmployeeReadCapability(route,kind,"roster","roster");
            MapEmployeeReadCapability(route,kind,"roster-register","roster-register");
        }
    }
    private static void MapEmployeeReadCapability(RouteGroupBuilder route,CentralPartnerKind kind,string path,string capability)
    {
        route.MapGet("/{partnerId:guid}/staff-nominations/employee-"+path+"-access",(Guid partnerId,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,CancellationToken ct)=>PlanGrantList(kind,capability,partnerId,h,p,users,db,provisioning,c,ct));
        route.MapPut("/{partnerId:guid}/staff-nominations/{nominationId:guid}/"+path+"-access",(Guid partnerId,Guid nominationId,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,TimeProvider time,CancellationToken ct)=>ChangePlanGrant(kind,capability,partnerId,nominationId,h,p,users,db,provisioning,c,time,false,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/{partnerId:guid}/staff-nominations/{nominationId:guid}/"+path+"-access/revoke",(Guid partnerId,Guid nominationId,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,
            CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,TimeProvider time,CancellationToken ct)=>ChangePlanGrant(kind,capability,partnerId,nominationId,h,p,users,db,provisioning,c,time,true,ct)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/{partnerId:guid}/employee-"+capability,(Guid partnerId,int? page,HttpContext h,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration c,CancellationToken ct)=>ReadPlans(kind,capability,partnerId,page,h,p,db,c,ct));
    }
    private static bool PlansEnabled(CentralPartnerKind kind,string capability,IConfiguration c)
    {
        if(!Enabled(kind,c)||!c.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled")||
           !c.GetValue<bool>("CentralPartnerDirectory:StaffDelegationsEnabled")||!c.GetValue<bool>("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled"))return false;
        return (kind,capability) switch {
          (CentralPartnerKind.Bank,"plans")=>c.GetValue<bool>("PartnerStaff:BankEmployeePlanReadEnabled")&&c.GetValue<bool>("BankReadSummary:RuntimeEnabled")&&c.GetValue<bool>("BankPlanAuthoring:RuntimeEnabled"),
          (CentralPartnerKind.Bank,"requests")=>c.GetValue<bool>("PartnerStaff:BankEmployeeRequestReadEnabled")&&c.GetValue<bool>("BankReadSummary:RuntimeEnabled")&&c.GetValue<bool>("BankReadSummary:RequestReferencesRuntimeEnabled"),
          (CentralPartnerKind.Organization,"plans")=>c.GetValue<bool>("PartnerStaff:OrganizationEmployeePlanReadEnabled")&&c.GetValue<bool>("OrganizationPanel:ReadEnabled"),
          (CentralPartnerKind.Organization,"cases")=>c.GetValue<bool>("PartnerStaff:OrganizationEmployeeCaseReadEnabled")&&c.GetValue<bool>("OrganizationPanel:ReadEnabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:Enabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:CustomerConsentEnabled"),
          (CentralPartnerKind.Organization,"roster")=>c.GetValue<bool>("PartnerStaff:OrganizationEmployeeRosterReadEnabled")&&OrganizationBeneficiaryEligibility.Enabled(c)&&c.GetValue<bool>("OrganizationPanel:ReadEnabled"),
          (CentralPartnerKind.Organization,"roster-register")=>c.GetValue<bool>("PartnerStaff:OrganizationEmployeeRosterRegisterEnabled")&&OrganizationBeneficiaryEligibility.Enabled(c)&&c.GetValue<bool>("OrganizationPanel:ReadEnabled"),
          _=>false
        };
    }
    private sealed class PlanAuthority
    {
        public Guid NominationId{get;set;}public Guid ProvisioningId{get;set;}public Guid Subject{get;set;}
        public DateTimeOffset DelegationAtUtc{get;set;}public DateTimeOffset ReadAtUtc{get;set;}public DateTimeOffset? PlanAtUtc{get;set;}
    }
    private static Task<PlanAuthority?> UpstreamPlanAuthority(CharkhooneDbContext db,CentralPartnerKind kind,string capability,Guid partner,StaffDelegationActor actor,CancellationToken ct)=>
        db.Database.SqlQuery<PlanAuthority>(kind==CentralPartnerKind.Bank?(FormattableString)$"""
            SELECT n."Id" AS "NominationId",p."Id" AS "ProvisioningId",p."Subject",d."AuthorizedAtUtc" AS "DelegationAtUtc",s."AuthorizedAtUtc" AS "ReadAtUtc",CASE WHEN {capability}='plans' THEN g."AuthorizedAtUtc" ELSE q."AuthorizedAtUtc" END AS "PlanAtUtc"
            FROM central_bank_directory b JOIN central_bank_manager_nominations n ON n."PartnerId"=b."Id"
            JOIN users u ON u."Id"=n."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            JOIN central_bank_staff_delegations d ON d."NominationId"=n."Id" JOIN central_bank_read_summary_grants s ON s."NominationId"=n."Id" AND s."Capability"='summary'
            LEFT JOIN central_bank_plan_authoring_grants g ON g."NominationId"=n."Id"
            LEFT JOIN central_bank_read_summary_grants q ON q."NominationId"=n."Id" AND q."Capability"='request-references'
            WHERE b."Id"={partner} AND n."UserId"={actor.UserId} AND u."OidcSubject"={actor.Subject} AND n."CancelledAtUtc" IS NULL
              AND p."Category"='bank-manager' AND p."BankId"={partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={actor.VerifiedMobile}
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."Subject"=u."OidcSubject"
              AND s."RevokedAtUtc" IS NULL AND s."Subject"=u."OidcSubject" AND s."BankId"=b."BankId"
              AND (({capability}='plans' AND g."RevokedAtUtc" IS NULL AND g."Subject"=u."OidcSubject" AND g."BankId"=b."BankId") OR ({capability}='requests' AND q."RevokedAtUtc" IS NULL AND q."Subject"=u."OidcSubject" AND q."BankId"=b."BankId"))
            """:(FormattableString)$"""
            SELECT n."Id" AS "NominationId",p."Id" AS "ProvisioningId",p."Subject",d."AuthorizedAtUtc" AS "DelegationAtUtc",g."AuthorizedAtUtc" AS "ReadAtUtc",CASE WHEN {capability}='cases' THEN a."AuthorizedAtUtc" WHEN {capability} IN ('roster','roster-register') THEN f."AuthorizedAtUtc" ELSE NULL::timestamptz END AS "PlanAtUtc"
            FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            JOIN central_organization_staff_delegations d ON d."NominationId"=n."Id" JOIN central_organization_read_grants g ON g."NominationId"=n."Id"
            LEFT JOIN organization_plan_acceptance_grants a ON a."NominationId"=n."Id"
            LEFT JOIN central_organization_beneficiary_grants f ON f."NominationId"=n."Id"
            WHERE n."PartnerId"={partner} AND n."UserId"={actor.UserId} AND u."OidcSubject"={actor.Subject} AND n."CancelledAtUtc" IS NULL
              AND p."Category"='organization-manager' AND p."OrganizationId"={partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={actor.VerifiedMobile}
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL AND g."Subject"=u."OidcSubject"
              AND ({capability}='plans' OR ({capability}='cases' AND a."Subject"=u."OidcSubject" AND a."RevokedAtUtc" IS NULL) OR ({capability} IN ('roster','roster-register') AND f."Subject"=u."OidcSubject" AND f."RevokedAtUtc" IS NULL))
            """).SingleOrDefaultAsync(ct);

    private sealed class PlanGrantRow
    {public Guid Id{get;set;}public Guid EmployeeNominationId{get;set;}public Guid ManagerUserId{get;set;}public Guid EmployeeUserId{get;set;}}
    private static Task<List<PlanGrantRow>> ValidPlanGrants(CharkhooneDbContext db,CentralPartnerKind kind,string capability,Guid partner,Guid? subject,string? phone,CancellationToken ct)=>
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
            LEFT JOIN central_bank_plan_authoring_grants g ON g."NominationId"=n."Id"
            LEFT JOIN central_bank_read_summary_grants q ON q."NominationId"=n."Id" AND q."Capability"='request-references'
            WHERE b."Id"={partner} AND x."Capability"={capability} AND x."RevokedAtUtc" IS NULL AND e."CancelledAtUtc" IS NULL AND n."CancelledAtUtc" IS NULL
              AND ep."Category"='bank-staff' AND ep."BankId"=b."Id" AND ep."OrganizationId" IS NULL AND ep."BrokerageId" IS NULL AND ep."State"='created' AND ep."ActivationState"='activated'
              AND mp."Category"='bank-manager' AND mp."BankId"=b."Id" AND mp."OrganizationId" IS NULL AND mp."BrokerageId" IS NULL AND mp."State"='created' AND mp."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=ep."Subject" AND p."Id"<>ep."Id")
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=mp."Subject" AND p."Id"<>mp."Id")
              AND ({subject}::uuid IS NULL OR ep."Subject"={subject}) AND ({phone}::text IS NULL OR ep."ExpectedMobile"={phone})
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."AuthorizedAtUtc"=x."DelegationAtUtc" AND d."Subject"=mu."OidcSubject"
              AND s."RevokedAtUtc" IS NULL AND s."AuthorizedAtUtc"=x."ReadAtUtc" AND s."Subject"=mu."OidcSubject" AND s."BankId"=b."BankId"
              AND (({capability}='plans' AND g."RevokedAtUtc" IS NULL AND g."AuthorizedAtUtc"=x."PlanAtUtc" AND g."Subject"=mu."OidcSubject" AND g."BankId"=b."BankId") OR ({capability}='requests' AND q."RevokedAtUtc" IS NULL AND q."AuthorizedAtUtc"=x."PlanAtUtc" AND q."Subject"=mu."OidcSubject" AND q."BankId"=b."BankId"))
            LIMIT 1001
            """:(FormattableString)$"""
            SELECT x."Id",x."EmployeeNominationId",x."ManagerUserId",x."EmployeeUserId" FROM scoped_partner_employee_plan_grants x
            JOIN central_organization_staff_nominations e ON e."Id"=x."EmployeeNominationId" AND e."PartnerId"=x."OrganizationId" AND e."UserId"=x."EmployeeUserId"
            JOIN users eu ON eu."Id"=e."UserId" JOIN central_account_provisioning ep ON ep."Id"=x."EmployeeProvisioningId" AND ep."Subject"=x."EmployeeSubject" AND ep."Subject"::text=eu."OidcSubject"
            JOIN scoped_partner_employee_role_issuances r ON r."ProvisioningId"=ep."Id" AND r."OrganizationId"=x."OrganizationId" AND r."BankId" IS NULL AND r."EmployeeUserId"=e."UserId" AND r."Subject"=ep."Subject" AND r."State"='assigned'
            JOIN central_organization_manager_nominations n ON n."Id"=x."ManagerNominationId" AND n."PartnerId"=x."OrganizationId" AND n."UserId"=x."ManagerUserId"
            JOIN users mu ON mu."Id"=n."UserId" JOIN central_account_provisioning mp ON mp."Id"=x."ManagerProvisioningId" AND mp."Subject"=x."ManagerSubject" AND mp."Subject"::text=mu."OidcSubject"
            JOIN central_organization_staff_delegations d ON d."NominationId"=n."Id" JOIN central_organization_read_grants g ON g."NominationId"=n."Id"
            LEFT JOIN organization_plan_acceptance_grants a ON a."NominationId"=n."Id"
            LEFT JOIN central_organization_beneficiary_grants f ON f."NominationId"=n."Id"
            WHERE x."OrganizationId"={partner} AND x."Capability"={capability} AND x."RevokedAtUtc" IS NULL AND e."CancelledAtUtc" IS NULL AND n."CancelledAtUtc" IS NULL
              AND ep."Category"='organization-staff' AND ep."OrganizationId"={partner} AND ep."BankId" IS NULL AND ep."BrokerageId" IS NULL AND ep."State"='created' AND ep."ActivationState"='activated'
              AND mp."Category"='organization-manager' AND mp."OrganizationId"={partner} AND mp."BankId" IS NULL AND mp."BrokerageId" IS NULL AND mp."State"='created' AND mp."ActivationState"='activated'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=ep."Subject" AND p."Id"<>ep."Id")
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"=mp."Subject" AND p."Id"<>mp."Id")
              AND ({subject}::uuid IS NULL OR ep."Subject"={subject}) AND ({phone}::text IS NULL OR ep."ExpectedMobile"={phone})
              AND d."CanNominate" AND d."RevokedAtUtc" IS NULL AND d."AuthorizedAtUtc"=x."DelegationAtUtc" AND d."Subject"=mu."OidcSubject"
              AND g."RevokedAtUtc" IS NULL AND g."AuthorizedAtUtc"=x."ReadAtUtc" AND g."Subject"=mu."OidcSubject"
              AND ({capability}='plans' OR ({capability}='cases' AND a."Subject"=mu."OidcSubject" AND a."RevokedAtUtc" IS NULL AND a."AuthorizedAtUtc"=x."PlanAtUtc") OR ({capability} IN ('roster','roster-register') AND f."Subject"=mu."OidcSubject" AND f."RevokedAtUtc" IS NULL AND f."AuthorizedAtUtc"=x."PlanAtUtc"))
            LIMIT 1001
            """).ToListAsync(ct);
    private static async Task<IResult> PlanGrantList(CentralPartnerKind kind,string capability,Guid partner,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,CancellationToken ct)
    {
        h.Response.Headers.CacheControl="private, no-store";
        if(!PlansEnabled(kind,capability,c))return Results.NotFound();
        if(await Manager(kind,p,users,ct) is not {} actor)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct))return Results.NotFound();
        var rows=await ValidPlanGrants(db,kind,capability,partner,null,null,ct);
        return rows.Count>1000?Results.Conflict():Results.Ok(new{partnerId=partner,canGrant=await UpstreamPlanAuthority(db,kind,capability,partner,actor,ct)is not null,grantedNominationIds=rows.Select(x=>x.EmployeeNominationId)});
    }
    private static async Task<IResult> ChangePlanGrant(CentralPartnerKind kind,string capability,Guid partner,Guid nomination,HttpContext h,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfCentralAccountProvisioning provisioning,IConfiguration c,TimeProvider time,bool revoke,CancellationToken ct)
    {
        h.Response.Headers.CacheControl="private, no-store";
        if(!PlansEnabled(kind,capability,c))return Results.NotFound();
        if(await Manager(kind,p,users,ct) is not {} actor)return Results.Forbid();
        if(partner==Guid.Empty||nomination==Guid.Empty||h.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await provisioning.RequireCurrentScopedPartnerManagerAsync(kind,partner,actor,ct))return Results.NotFound();
        Guid? bank=kind==CentralPartnerKind.Bank?partner:null,org=kind==CentralPartnerKind.Organization?partner:null;
        var prior=await db.Database.SqlQuery<PlanGrantRow>($"""
            SELECT "Id","EmployeeNominationId","ManagerUserId","EmployeeUserId" FROM scoped_partner_employee_plan_grants WHERE "BankId" IS NOT DISTINCT FROM {bank} AND "OrganizationId" IS NOT DISTINCT FROM {org}
               AND "EmployeeNominationId"={nomination} AND "Capability"={capability} AND "RevokedAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        var now=time.GetUtcNow();
        if(revoke&&prior is null)return Results.NoContent();
        if(!revoke)
        {
            var a=await UpstreamPlanAuthority(db,kind,capability,partner,actor,ct);
            if(a is null)return Results.Forbid();
            var e=await CurrentTarget(db,kind,partner,nomination,ct);
            if(e is null||e.UserId==actor.UserId||!await db.Database.SqlQuery<bool>($"""
                 SELECT EXISTS(SELECT 1 FROM scoped_partner_employee_role_issuances WHERE "ProvisioningId"={e.ProvisioningId} AND "BankId" IS NOT DISTINCT FROM {bank} AND "OrganizationId" IS NOT DISTINCT FROM {org} AND "EmployeeUserId"={e.UserId} AND "Subject"={e.Subject} AND "State"='assigned') AS "Value"
                 """).SingleAsync(ct))return Results.NotFound();
            if(prior is not null&&(await ValidPlanGrants(db,kind,capability,partner,e.Subject,e.ExpectedMobile,ct)).Any(x=>x.Id==prior.Id))return Results.NoContent();
            if(prior is not null&&await ClosePlanGrant(db,prior.Id,actor.UserId,now,ct)!=1)return Results.Conflict();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO scoped_partner_employee_plan_grants ("Id","Capability","BankId","OrganizationId","EmployeeNominationId","EmployeeProvisioningId","EmployeeSubject","EmployeeUserId","ManagerNominationId","ManagerProvisioningId","ManagerSubject","ManagerUserId","DelegationAtUtc","ReadAtUtc","PlanAtUtc","AuthorizedAtUtc")
                VALUES ({Guid.NewGuid()},{capability},{bank},{org},{nomination},{e.ProvisioningId},{e.Subject},{e.UserId},{a.NominationId},{a.ProvisioningId},{a.Subject},{actor.UserId},{a.DelegationAtUtc},{a.ReadAtUtc},{a.PlanAtUtc},{now})
                """,ct);
            Audit(db,kind,partner,actor.UserId,e.UserId,"partner_employee_"+capability+"_granted",now);
        }else{
            if(await ClosePlanGrant(db,prior!.Id,actor.UserId,now,ct)!=1)return Results.Conflict();
            Audit(db,kind,partner,actor.UserId,prior!.EmployeeUserId,"partner_employee_"+capability+"_revoked",now);
        }
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static Task<int> ClosePlanGrant(CharkhooneDbContext db,Guid id,Guid manager,DateTimeOffset now,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($"""
        UPDATE scoped_partner_employee_plan_grants SET "RevokedBy"={manager},"RevokedAtUtc"={now} WHERE "Id"={id} AND "RevokedAtUtc" IS NULL
        """,ct);
    private sealed class EmployeePlanRow{public Guid Id{get;set;}public string Title{get;set;}="";public string Version{get;set;}="";public string BankName{get;set;}="";public int TermMonths{get;set;}public string InterestTerms{get;set;}="";}
    private static async Task<IResult> ReadPlans(CentralPartnerKind kind,string capability,Guid partner,int? page,HttpContext h,ClaimsPrincipal p,CharkhooneDbContext db,IConfiguration c,CancellationToken ct)
    {
        h.Response.Headers.CacheControl="private, no-store";
        if(!PlansEnabled(kind,capability,c))return Results.NotFound();
        if(!Principal(kind,p,out var subject,out var mobile))return Results.Forbid();
        var number=page??1;if(number<1||number>10000||partner==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var own=await Rows(db,kind,subject,mobile,partner,0,2,ct);
        if(own.Count!=1)return Results.NotFound();
        if((await ValidPlanGrants(db,kind,capability,partner,subject,mobile,ct)).Count!=1)return Results.Forbid();
        var offset=(number-1)*25;
        if(capability!="plans")
        {
            IResult result=capability switch {
                "requests"=>await ReadEmployeeRequests(db,partner,own[0].Name,number,offset,ct),
                "cases"=>await ReadEmployeeCases(db,partner,own[0].Name,number,offset,ct),
                "roster"=>await ReadEmployeeRoster(db,partner,own[0].Name,number,offset,ct),
                "roster-register"=>await ReadEmployeeRosterRegister(db,c,partner,ct),
                _=>Results.NotFound()
            };
            await tx.CommitAsync(ct);return result;
        }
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
    private sealed class EmployeeStatusRow{public Guid Id{get;set;}public string Title{get;set;}="";public string Version{get;set;}="";public string Status{get;set;}="";public DateTimeOffset CreatedAtUtc{get;set;}}
    private static async Task<IResult> ReadEmployeeRequests(CharkhooneDbContext db,Guid partner,string name,int page,int offset,CancellationToken ct)
    {
        var rows=await db.Database.SqlQuery<EmployeeStatusRow>($"""
            SELECT a."Id",v."Title",v."Version",a."Status",a."CreatedAtUtc"
            FROM credit_applications a JOIN bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
            JOIN central_bank_directory b ON b."BankId"=v."BankId"
            WHERE b."Id"={partner} AND a."Status" IN ('BankApprovalPending','FundingPending','ApprovedFunded')
            ORDER BY a."CreatedAtUtc" DESC,a."Id" LIMIT 26 OFFSET {offset}
            """).ToListAsync(ct);
        return Results.Ok(new{partnerId=partner,name,page,hasMore=rows.Count>25,items=rows.Take(25)});
    }
    private static async Task<IResult> ReadEmployeeCases(CharkhooneDbContext db,Guid partner,string name,int page,int offset,CancellationToken ct)
    {
        // Only active affirmative organization consent, never general customer cases or identities.
        var rows=await db.Database.SqlQuery<EmployeeStatusRow>($"""
            SELECT s."Id",p."Title",p."Version",s."ConsentedAtUtc" AS "CreatedAtUtc",
                CASE WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" AND c.n=1 THEN 'ContractLinked'
                     WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" THEN 'PlanBound'
                     WHEN a."BankLoanPlanId" IS NULL AND a."BankLoanPlanVersion" IS NULL AND a."Status"='PlanSelectionPending' THEN 'AwaitingStructuredProcessing'
                     ELSE 'ClosedUnbound' END AS "Status"
            FROM organization_case_plan_consents s
            JOIN credit_applications a ON a."Id"=s."ApplicationId" AND a."ApplicantUserId"=s."ApplicantUserId"
            JOIN bank_loan_plan_versions p ON p."Id"=s."PlanVersionId"
            JOIN organization_beneficiary_roster r ON r."Id"=s."RosterId" AND r."OrganizationId"=s."OrganizationId"
            JOIN organization_beneficiary_account_consents ac ON ac."Id"=s."AccountConsentId" AND ac."RosterId"=r."Id" AND ac."UserId"=s."ApplicantUserId"
            LEFT JOIN LATERAL (SELECT count(*)::int AS n FROM lease_contracts lc WHERE lc."CreditApplicationId"=a."Id" AND lc."TenantUserId"=a."ApplicantUserId" AND lc."BankLoanPlanId"=p."PlanId" AND lc."BankLoanPlanVersion"=p."Version") c ON true
            WHERE s."OrganizationId"={partner} AND s."WithdrawnAtUtc" IS NULL AND r."RevokedAtUtc" IS NULL AND ac."RevokedAtUtc" IS NULL AND ac."VerifiedUntilUtc">CURRENT_TIMESTAMP
            ORDER BY s."ConsentedAtUtc" DESC,s."Id" LIMIT 26 OFFSET {offset}
            """).ToListAsync(ct);
        return Results.Ok(new{partnerId=partner,name,page,hasMore=rows.Count>25,items=rows.Take(25)});
    }
    private sealed class EmployeeRosterRow{public Guid Id{get;set;}public string? FirstName{get;set;}public string? LastName{get;set;}public string LastFour{get;set;}="";public string? MobileLastFour{get;set;}public DateTimeOffset AddedAtUtc{get;set;}}
    private static async Task<IResult> ReadEmployeeRoster(CharkhooneDbContext db,Guid partner,string name,int page,int offset,CancellationToken ct)
    {
        var rows=await db.Database.SqlQuery<EmployeeRosterRow>($"""
            SELECT "Id","FirstName","LastName","LastFour","MobileLastFour","AddedAtUtc"
            FROM organization_beneficiary_roster WHERE "OrganizationId"={partner} AND "RevokedAtUtc" IS NULL
            ORDER BY "AddedAtUtc" DESC,"Id" LIMIT 26 OFFSET {offset}
            """).ToListAsync(ct);
        return Results.Ok(new{partnerId=partner,name,page,hasMore=rows.Count>25,items=rows.Take(25).Select(r=>new{r.Id,r.FirstName,r.LastName,maskedNationalId="••••••"+r.LastFour,maskedMobile=r.MobileLastFour is null?null:"•••••••"+r.MobileLastFour,r.AddedAtUtc})});
    }

    internal static bool RosterEmployeeRegistrationPrincipal(ClaimsPrincipal p,out Guid subject,out string mobile)=>
        Principal(CentralPartnerKind.Organization,p,out subject,out mobile);
    internal static async Task<Guid> RosterEmployeeRegistrationActor(CharkhooneDbContext db,IConfiguration c,Guid organization,Guid subject,string mobile,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null||!PlansEnabled(CentralPartnerKind.Organization,"roster-register",c))return Guid.Empty;
        var rows=await ValidPlanGrants(db,CentralPartnerKind.Organization,"roster-register",organization,subject,mobile,ct);
        return rows.Count==1?rows[0].EmployeeUserId:Guid.Empty;
    }
    private static async Task<IResult> ReadEmployeeRosterRegister(CharkhooneDbContext db,IConfiguration c,Guid organization,CancellationToken ct)
    {
        var key=OrganizationBeneficiaryEligibility.ReadKey(c);
        if(key is null)return Results.StatusCode(503);
        try{
            var match=await OrganizationBeneficiaryEligibility.KeyMatchesAsync(db,key,false,ct)||
                !await db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster_key) AS "Value" """).SingleAsync(ct);
            return match?Results.Ok(new{partnerId=organization,canRegister=true}):Results.StatusCode(503);
        }finally{System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);}
    }

}
