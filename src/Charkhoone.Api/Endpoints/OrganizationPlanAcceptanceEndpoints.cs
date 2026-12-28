using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

public static class OrganizationPlanAcceptanceEndpoints
{
    public static RouteGroupBuilder MapOrganizationPlanAcceptanceEndpoints(this RouteGroupBuilder api)
    {
        var r=api.MapGroup("/partners/organizations/{partnerId:guid}/plan-acceptance/{planVersionId:guid}")
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        r.MapGet("",Read);
        api.MapGet("/partners/organizations/{partnerId:guid}/plan-acceptance-access",Access).RequireAuthorization();
        api.MapGet("/partners/organizations/{partnerId:guid}/plan-acceptance-summary",ReadSummary).RequireAuthorization();

        r.MapPost("",Accept);
        r.MapPost("/{acceptanceId:guid}/revoke",Revoke);
        var g=api.MapGroup("/admin/organizations/{partnerId:guid}/manager-nominations/{nominationId:guid}/organization-plan-acceptance-grant")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        g.MapGet("",ReadGrant);
        g.MapPut("",(Guid partnerId,Guid nominationId,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            ChangeGrant(partnerId,nominationId,req,principal,users,db,config,time,false,ct));
        g.MapPost("/revoke",(Guid partnerId,Guid nominationId,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            ChangeGrant(partnerId,nominationId,req,principal,users,db,config,time,true,ct));
        OrganizationCaseConsentEndpoints.Map(api);
        OrganizationMemberPlanAssignmentEndpoints.Map(api);
        return api;
    }
    private static bool Runtime(IConfiguration c)=>c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&c.GetValue<bool>("OrganizationPanel:ReadEnabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:Enabled");
    private static bool Admin(IConfiguration c)=>c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:GrantAdministrationEnabled");
    internal static string? VerifiedMobile(ClaimsPrincipal p)
    {
        if(!p.HasClaim("charkhoone_roles","organization-staff")||
           !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
           !Guid.TryParseExact(p.FindFirstValue("sub"),"D",out var subject)||subject==Guid.Empty)return null;
        var v=p.FindFirstValue("phone_number");
        var local=v is {Length:13}&&v.StartsWith("+98",StringComparison.Ordinal)?"0"+v[3..]:v;
        return local is {Length:11}&&local.StartsWith("09",StringComparison.Ordinal)&&local.All(char.IsAsciiDigit)?local:null;
    }
    private static Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)=>
        p.FindFirstValue("sub") is {Length:>0} s?users.FindInternalUserIdAsync(s,ct):Task.FromResult<Guid?>(null);
    internal static Task<Guid> LockOrg(CharkhooneDbContext db,Guid org,CancellationToken ct)=>db.Database.SqlQuery<Guid>($"""
        SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id"={org} FOR UPDATE
        """).SingleOrDefaultAsync(ct);

    internal sealed class ManagerRow {public Guid UserId{get;set;}public Guid NominationId{get;set;}public string OrganizationName{get;set;}="";}
    internal static Task<ManagerRow?> Manager(CharkhooneDbContext db,Guid org,string subject,string mobile,CancellationToken ct)=>
        db.Database.SqlQuery<ManagerRow>($"""
            SELECT DISTINCT n."UserId",n."Id" AS "NominationId",o."Name" AS "OrganizationName"
            FROM central_organization_directory o
            JOIN central_organization_manager_nominations n ON n."PartnerId"=o."Id" AND n."CancelledAtUtc" IS NULL
            JOIN users u ON u."Id"=n."UserId" AND u."OidcSubject"={subject}
            JOIN central_organization_read_grants r ON r."NominationId"=n."Id" AND r."Subject"=u."OidcSubject" AND r."RevokedAtUtc" IS NULL
            JOIN organization_plan_acceptance_grants g ON g."NominationId"=n."Id" AND g."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE o."Id"={org} AND p."Category"='organization-manager' AND p."OrganizationId"=o."Id"
              AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={mobile}
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND
                  (x."Category"<>'organization-manager' OR x."OrganizationId" IS DISTINCT FROM o."Id" OR x."State"<>'created' OR x."ActivationState"<>'activated'))
            """).SingleOrDefaultAsync(ct);
    internal sealed class PlanRow {public Guid Id{get;set;}public string Title{get;set;}="";public string Version{get;set;}="";public string BankName{get;set;}="";public string InterestTerms{get;set;}="";public int TermMonths{get;set;}public string? StructuredDetailsJson{get;set;}public bool CanAccept{get;set;}}
    private static Task<PlanRow?> Plan(CharkhooneDbContext db,Guid org,Guid id,CancellationToken ct)=>db.Database.SqlQuery<PlanRow>($"""
        SELECT p."Id",p."Title",p."Version",b."Name" AS "BankName",p."InterestTerms",p."TermMonths",p."StructuredDetailsJson",
          (p."Status"='Published' AND EXISTS (SELECT 1 FROM bank_loan_plan_organizations o WHERE o."OrganizationId"={org} AND o."PlanVersionId"=p."Id")) AS "CanAccept"
        FROM bank_loan_plan_versions p JOIN central_bank_directory b ON b."BankId"=p."BankId"
        WHERE p."Id"={id} AND p."Scope"='Organizational' AND
          (EXISTS (SELECT 1 FROM bank_loan_plan_organizations o WHERE o."OrganizationId"={org} AND o."PlanVersionId"=p."Id" AND p."Status"='Published')
           OR EXISTS (SELECT 1 FROM organization_plan_acceptances a WHERE a."OrganizationId"={org} AND a."PlanVersionId"=p."Id"))
        """).SingleOrDefaultAsync(ct);
    // The parent plan authoring contract guarantees immutable structured conditions.
    // Read them defensively and project only the financial facts (never organization IDs).
    internal sealed record PlanTerms(string AnnualRatePercent,string MinFinanceToman,string MaxFinanceToman,
        string TotalResourcesToman,string StartsOn,string EndsOn,string[] Grades);
    internal static PlanTerms? ReadTerms(PlanRow plan,Guid org)
    {
        if(plan.StructuredDetailsJson is not {Length:>0 and <=8192} raw)return null;
        try
        {
            using var doc=JsonDocument.Parse(raw);var x=doc.RootElement;
            if(!ExactFields(x,"scope","termMonths","annualRatePercent","minFinanceToman","maxFinanceToman","totalResourcesToman","startsOn","endsOn","grades","organizationIds")||
                x.GetProperty("scope").GetString()!="Organizational"||x.GetProperty("termMonths").GetInt32()!=plan.TermMonths||plan.TermMonths is <1 or >120)return null;
            var ids=x.GetProperty("organizationIds").EnumerateArray().Select(v=>v.GetGuid()).ToArray();
            if(ids.Length is <1 or >100||!ids.Contains(org)||ids.Any(v=>v==Guid.Empty)||ids.Distinct().Count()!=ids.Length)return null;
            var grades=x.GetProperty("grades").EnumerateArray().Select(v=>v.GetString()??"").ToArray();
            if(grades.Length is <1 or >15||grades.Distinct().Count()!=grades.Length||grades.Any(g=>g.Length!=2||g[0] is <'A' or >'E'||g[1] is <'1' or >'3'))return null;
            string? rate=x.GetProperty("annualRatePercent").GetString(),min=x.GetProperty("minFinanceToman").GetString(),max=x.GetProperty("maxFinanceToman").GetString(),total=x.GetProperty("totalResourcesToman").GetString();
            if(rate is null||rate.Length is <1 or >8||!rate.All(c=>char.IsAsciiDigit(c)||c=='.')||
                !decimal.TryParse(rate,System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var rv)||rv is <0 or >100||rv!=decimal.Round(rv,4)||
                !Amount(min,out var mn)||!Amount(max,out var mx)||!Amount(total,out var tt)||mn>mx||mx>tt)return null;
            var starts=x.GetProperty("startsOn").GetString();var ends=x.GetProperty("endsOn").GetString();
            if(!DateOnly.TryParseExact(starts,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var start)||
                !DateOnly.TryParseExact(ends,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var end)||start>end)return null;
            return new(rate,min!,max!,total!,starts!,ends!,grades);
        }
        catch(JsonException){return null;}catch(InvalidOperationException){return null;}catch(FormatException){return null;}
    }
    private static bool Amount(string? v,out decimal amount)
    {
        amount=0;
        return v is {Length:>0 and <=18}&&v.All(char.IsAsciiDigit)&&decimal.TryParse(v,System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out amount)&&amount>0;
    }
    internal sealed class AcceptanceRow {public Guid Id{get;set;}public int OrganizationShareBps{get;set;}public DateTimeOffset AcceptedAtUtc{get;set;}public DateTimeOffset? RevokedAtUtc{get;set;}}
    private static Task<AcceptanceRow?> Acceptance(CharkhooneDbContext db,Guid org,Guid version,Guid id,CancellationToken ct)=>db.Database.SqlQuery<AcceptanceRow>($"""
        SELECT "Id","OrganizationShareBps","AcceptedAtUtc","RevokedAtUtc" FROM organization_plan_acceptances
        WHERE "Id"={id} AND "OrganizationId"={org} AND "PlanVersionId"={version} AND "RosterId" IS NULL
        """).SingleOrDefaultAsync(ct);
    private static async Task<JsonDocument?> RequestBody(HttpRequest req,CancellationToken ct)
    {
        if(!req.HasJsonContentType()||req.ContentLength is >4096)return null;
        if(req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)limit.MaxRequestBodySize=4096;
        try{return await JsonDocument.ParseAsync(req.Body,cancellationToken:ct);}
        catch(JsonException){return null;}catch(BadHttpRequestException){return null;}
    }
    private static bool ExactFields(JsonElement e,params string[] names)
    {
        if(e.ValueKind!=JsonValueKind.Object)return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        return e.EnumerateObject().All(x=>names.Contains(x.Name,StringComparer.Ordinal)&&seen.Add(x.Name))&&seen.Count==names.Length;
    }
    private static async Task<IResult> Access(Guid partnerId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty)return Results.BadRequest();
        return await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct) is null?Results.NotFound():Results.NoContent();
    }
    // One scoped page of real accepted payer shares, not a financial approval.
    // The existing independent manager grant is checked on every read.
    public sealed class SummaryRow
    {
        public Guid PlanVersionId { get; set; }
        public int? OrganizationShareBps { get; set; }
    }
    private static async Task<IResult> ReadSummary(Guid partnerId,int? page,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Runtime(config))return Results.NotFound();
        if(principal.HasClaim("charkhoone_roles","customer")||VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        var number=page??1;
        if(partnerId==Guid.Empty||number is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty||
            await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        var rows=await db.Database.SqlQuery<SummaryRow>($"""
            SELECT p."Id" AS "PlanVersionId", a."OrganizationShareBps"
            FROM public.bank_loan_plan_versions p
            JOIN public.bank_loan_plan_organizations o ON o."PlanVersionId"=p."Id" AND o."OrganizationId"={partnerId}
            JOIN public.central_bank_directory b ON b."BankId"=p."BankId"
            LEFT JOIN public.organization_plan_acceptances a ON a."OrganizationId"=o."OrganizationId"
                AND a."PlanVersionId"=p."Id" AND a."RevokedAtUtc" IS NULL AND a."RosterId" IS NULL
            WHERE p."Scope"='Organizational' AND p."Status"='Published'
            ORDER BY p."Id" OFFSET {(number-1)*25} LIMIT 26
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{organizationId=partnerId,page=number,pageSize=25,hasMore=rows.Count>25,items=rows.Take(25)});
    }
    private static async Task<IResult> Read(Guid partnerId,Guid planVersionId,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||planVersionId==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty)return Results.NotFound();
        var manager=await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct);if(manager is null)return Results.NotFound();
        var plan=await Plan(db,partnerId,planVersionId,ct);if(plan is null)return Results.NotFound();
        var rows=await db.Database.SqlQuery<AcceptanceRow>($"""
            SELECT "Id","OrganizationShareBps","AcceptedAtUtc","RevokedAtUtc" FROM organization_plan_acceptances
            WHERE "OrganizationId"={partnerId} AND "PlanVersionId"={planVersionId} AND "RosterId" IS NULL
            ORDER BY ("RevokedAtUtc" IS NULL) DESC,"AcceptedAtUtc" DESC,"Id" LIMIT 22
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        var details=ReadTerms(plan,partnerId);
        return Results.Ok(new{organizationId=partnerId,organizationName=manager.OrganizationName,
            plan=new{plan.Id,plan.Title,plan.Version,plan.BankName,plan.InterestTerms,plan.TermMonths,canAccept=plan.CanAccept&&details is not null,details},
            active=rows.SingleOrDefault(x=>x.RevokedAtUtc is null),history=rows.Where(x=>x.RevokedAtUtc is not null).Take(20),hasMoreHistory=rows.Count(x=>x.RevokedAtUtc is not null)>20});
    }
    private static async Task<IResult> Accept(Guid partnerId,Guid planVersionId,HttpRequest req,ClaimsPrincipal principal,
        IConfiguration config,CharkhooneDbContext db,TimeProvider time,CancellationToken ct)
    {
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||planVersionId==Guid.Empty)return Results.BadRequest();
        using var doc=await RequestBody(req,ct);if(doc is null||!ExactFields(doc.RootElement,"id","mode","organizationShareBps","confirm"))return Results.BadRequest();
        var body=doc.RootElement;
        if(body.GetProperty("confirm").ValueKind!=JsonValueKind.True||body.GetProperty("id").ValueKind!=JsonValueKind.String||
            !body.GetProperty("id").TryGetGuid(out var id)||id==Guid.Empty||body.GetProperty("mode").ValueKind!=JsonValueKind.String||
            body.GetProperty("organizationShareBps").ValueKind!=JsonValueKind.Number||!body.GetProperty("organizationShareBps").TryGetInt32(out var bps))return Results.BadRequest();
        var mode=body.GetProperty("mode").GetString();
        if(!(mode=="Organization"&&bps==10000||mode=="Tenant"&&bps==0||mode=="Shared"&&bps is >0 and <10000))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty)return Results.NotFound();
        var manager=await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct);if(manager is null)return Results.NotFound();
        // Lock exactly the published assigned version and allowance. No unrelated bank
        // or financial account is locked or mutated; plan withdrawal cannot race acceptance.
        var locked=await db.Database.SqlQuery<Guid>($"""
            SELECT p."Id" AS "Value" FROM bank_loan_plan_versions p
            JOIN bank_loan_plan_organizations o ON o."PlanVersionId"=p."Id"
            WHERE p."Id"={planVersionId} AND o."OrganizationId"={partnerId} AND p."Scope"='Organizational' AND p."Status"='Published'
            FOR SHARE OF p
            """).SingleOrDefaultAsync(ct);
        if(locked==Guid.Empty)return Results.NotFound();
        var plan=await Plan(db,partnerId,planVersionId,ct);
        if(plan is null||!plan.CanAccept||ReadTerms(plan,partnerId) is null)return Results.Conflict();
        var prior=await Acceptance(db,partnerId,planVersionId,id,ct);
        if(prior is not null)return prior.RevokedAtUtc is null&&prior.OrganizationShareBps==bps?Results.NoContent():Results.Conflict();
        var active=await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM organization_plan_acceptances WHERE "OrganizationId"={partnerId} AND "PlanVersionId"={planVersionId} AND "RevokedAtUtc" IS NULL AND "RosterId" IS NULL) AS "Value"
            """).SingleAsync(ct);
        if(active)return Results.Conflict();
        var now=time.GetUtcNow();
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO organization_plan_acceptances ("Id","OrganizationId","PlanVersionId","OrganizationShareBps","AcceptedNominationId","AcceptedBy","AcceptedAtUtc")
            VALUES({id},{partnerId},{planVersionId},{bps},{manager.NominationId},{manager.UserId},{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(inserted!=1)return Results.Conflict();
        Audit(db,id,manager.UserId,"organization_plan_accepted",$"organization:{partnerId:D}:plan-version:{planVersionId:D}",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static async Task<IResult> Revoke(Guid partnerId,Guid planVersionId,Guid acceptanceId,HttpRequest req,ClaimsPrincipal principal,
        IConfiguration config,CharkhooneDbContext db,TimeProvider time,CancellationToken ct)
    {
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||planVersionId==Guid.Empty||acceptanceId==Guid.Empty)return Results.BadRequest();
        using var doc=await RequestBody(req,ct);if(doc is null||!ExactFields(doc.RootElement,"confirm")||doc.RootElement.GetProperty("confirm").ValueKind!=JsonValueKind.True)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty)return Results.NotFound();
        var manager=await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct);if(manager is null)return Results.NotFound();
        var prior=await Acceptance(db,partnerId,planVersionId,acceptanceId,ct);if(prior is null)return Results.NotFound();
        if(prior.RevokedAtUtc is not null)return Results.NoContent();
        var now=time.GetUtcNow();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE organization_plan_acceptances SET "RevokedBy"={manager.UserId},"RevokedAtUtc"={now}
            WHERE "Id"={acceptanceId} AND "OrganizationId"={partnerId} AND "PlanVersionId"={planVersionId} AND "RevokedAtUtc" IS NULL AND "RosterId" IS NULL
            """,ct);
        Audit(db,acceptanceId,manager.UserId,"organization_plan_acceptance_revoked",$"organization:{partnerId:D}:plan-version:{planVersionId:D}",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }

    internal sealed class GrantRow {public Guid NominationId{get;set;}public Guid UserId{get;set;}public Guid PartnerId{get;set;}public DateTimeOffset AuthorizedAtUtc{get;set;}public DateTimeOffset? RevokedAtUtc{get;set;}}
    internal sealed class Target {public Guid UserId{get;set;}public string Subject{get;set;}="";}
    private static Task<GrantRow?> Grant(CharkhooneDbContext db,Guid p,Guid n,CancellationToken ct)=>db.Database.SqlQuery<GrantRow>($"""
        SELECT g."NominationId",n."UserId",n."PartnerId",g."AuthorizedAtUtc",g."RevokedAtUtc"
        FROM organization_plan_acceptance_grants g JOIN central_organization_manager_nominations n ON n."Id"=g."NominationId"
        WHERE n."PartnerId"={p} AND g."NominationId"={n}
        """).SingleOrDefaultAsync(ct);
    private static async Task<IResult> ReadGrant(Guid partnerId,Guid nominationId,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";if(!Admin(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is null)return Results.Forbid();
        if(partnerId==Guid.Empty||nominationId==Guid.Empty)return Results.BadRequest();
        var grant=await Grant(db,partnerId,nominationId,ct);return grant is null?Results.NotFound():Results.Ok(grant);
    }
    private static async Task<IResult> ChangeGrant(Guid p,Guid n,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,bool revoke,CancellationToken ct)
    {
        if(!Admin(config))return Results.NotFound();if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(p==Guid.Empty||n==Guid.Empty||req.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);if(await LockOrg(db,p,ct)==Guid.Empty)return Results.NotFound();
        var prior=await Grant(db,p,n,ct);var now=time.GetUtcNow();
        if(revoke)
        {
            if(prior is null)return Results.NotFound();if(prior.RevokedAtUtc is not null)return Results.NoContent();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE organization_plan_acceptance_grants SET "RevokedBy"={actor},"RevokedAtUtc"={now} WHERE "NominationId"={n} AND "RevokedAtUtc" IS NULL
                """,ct);
        }
        else
        {
            var target=await db.Database.SqlQuery<Target>($"""
                SELECT n."UserId",u."OidcSubject" AS "Subject" FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId"
                JOIN central_organization_read_grants r ON r."NominationId"=n."Id" AND r."Subject"=u."OidcSubject" AND r."RevokedAtUtc" IS NULL
                WHERE n."Id"={n} AND n."PartnerId"={p} AND n."CancelledAtUtc" IS NULL AND u."OidcSubject"<>''
                AND EXISTS(SELECT 1 FROM central_account_provisioning e WHERE e."Subject"::text=u."OidcSubject" AND e."Category"='organization-manager' AND e."OrganizationId"={p} AND e."State"='created' AND e."ActivationState"='activated')
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning e WHERE e."Subject"::text=u."OidcSubject" AND(e."Category"<>'organization-manager' OR e."OrganizationId" IS DISTINCT FROM {p} OR e."State"<>'created' OR e."ActivationState"<>'activated'))
                """).SingleOrDefaultAsync(ct);
            if(target is null)return Results.NotFound();if(target.UserId==actor)return Results.Conflict();
            if(prior is not null)return prior.RevokedAtUtc is null&&await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM organization_plan_acceptance_grants WHERE "NominationId"={n} AND "Subject"={target.Subject}) AS "Value"
                """).SingleAsync(ct)?Results.NoContent():Results.Conflict();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO organization_plan_acceptance_grants ("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc") VALUES({n},{target.Subject},{actor},{now})
                """,ct);
        }
        Audit(db,p,actor,revoke?"organization_plan_acceptance_grant_revoked":"organization_plan_acceptance_granted",$"nomination:{n:D}",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static void Audit(CharkhooneDbContext db,Guid id,Guid actor,string action,string reason,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="OrganizationPlanAcceptance",AggregateId=id,
            ActorId=$"user:{actor:D}",Action=action,Reason=reason,OccurredAtUtc=now});
}
