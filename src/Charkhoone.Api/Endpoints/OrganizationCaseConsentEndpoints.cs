using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// A customer's recorded request for an organizational plan is immutable
// consent evidence, NOT an approved loan, selected canonical finance plan,
// contract, ledger entry, or payment authority. Existing structured-plan
// funding/schedule consumers still fail closed.
internal static class OrganizationCaseConsentEndpoints
{
    private static bool ReadEnabled(IConfiguration config)=>config.GetValue<bool>("OrganizationPlanAcceptance:CustomerConsentEnabled")&&
        config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&config.GetValue<bool>("OrganizationPanel:ReadEnabled")&&
        config.GetValue<bool>("OrganizationPlanAcceptance:Enabled");
    private static bool CaptureEnabled(IConfiguration config)=>ReadEnabled(config)&&
        config.GetValue<bool>("BankPlanAuthoring:StructuredPublicationEnabled")&&OrganizationBeneficiaryAccountConsentEndpoints.Enabled(config);
    private static bool CanonicalSelectionEnabled(IConfiguration config)=>config.GetValue<bool>("OrganizationPlanAcceptance:CanonicalSelectionEnabled")&&CaptureEnabled(config);
    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/customer/organization-plan-offers",ReadOffers).RequireAuthorization();
        var customer=api.MapGroup("/credit-applications/{applicationId:guid}/organization-plan-consent").RequireAuthorization();
        customer.MapGet("",ReadCustomer);
        customer.MapPost("",Capture).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        customer.MapPost("/{selectionId:guid}/withdraw",Withdraw).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        customer.MapPost("/{selectionId:guid}/bind",BindCanonicalSelection).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        var cases=api.MapGroup("/partners/organizations/{partnerId:guid}/cases").RequireAuthorization();
        cases.MapGet("",ReadCases);
        cases.MapGet("/export",ExportCases).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    public sealed class ConsentLink {public Guid Id{get;set;}public Guid OrganizationId{get;set;}public Guid RosterId{get;set;}}
    public sealed class ChoiceRow
    {
        public Guid AcceptanceId{get;set;}public Guid OrganizationId{get;set;}public Guid PlanVersionId{get;set;}
        public int OrganizationShareBps{get;set;}public string OrganizationName{get;set;}="";
        public string Title{get;set;}="";public string Version{get;set;}="";public string BankName{get;set;}="";
        public string InterestTerms{get;set;}="";public int TermMonths{get;set;}public string? StructuredDetailsJson{get;set;}
    }
    public sealed class ChoiceInput {public Guid AcceptanceId{get;set;}public Guid OrganizationId{get;set;}public Guid PlanVersionId{get;set;}public int OrganizationShareBps{get;set;}}
    public sealed class CaseRow
    {
        public Guid Id{get;set;}public Guid AcceptanceId{get;set;}public Guid OrganizationId{get;set;}public Guid PlanVersionId{get;set;}
        public string OrganizationName{get;set;}="";public string Title{get;set;}="";public string Version{get;set;}="";public string BankName{get;set;}="";
        public int OrganizationShareBps{get;set;}public int TenantShareBps{get;set;}public DateTimeOffset ConsentedAtUtc{get;set;}public DateTimeOffset? WithdrawnAtUtc{get;set;}
        public string? FirstName{get;set;}public string? LastName{get;set;}public string CaseState{get;set;}="";public string? ContractStatus{get;set;}
        public bool CanWithdraw{get;set;}
    }

    private static bool Customer(ClaimsPrincipal principal,out string subject)
    {
        subject=principal.FindFirstValue("sub")??"";
        return principal.Identity?.IsAuthenticated==true&&subject.Length is >0 and <=256&&
            principal.HasClaim("charkhoone_roles","customer")&&!principal.FindAll("charkhoone_roles").Any(c=>c.Value!="customer");
    }
    private static async Task<CreditApplicationRow?> LockOwnedApplication(CharkhooneDbContext db,Guid id,string subject,CancellationToken ct)=>
        await db.CreditApplications.FromSqlInterpolated($"""
            SELECT a.* FROM public.credit_applications a JOIN public.users u ON u."Id"=a."ApplicantUserId"
            WHERE a."Id"={id} AND u."OidcSubject"={subject} FOR UPDATE OF a
            """).SingleOrDefaultAsync(ct);
    private static bool Pending(CreditApplicationRow a)=>a.Status==CreditApplicationStatus.PlanSelectionPending&&
        a.BankLoanPlanId is null&&string.IsNullOrWhiteSpace(a.BankLoanPlanVersion);

    private static async Task<IReadOnlyList<ConsentLink>> Links(CharkhooneDbContext db,IConfiguration config,IPhoneNationalMatchService matches,
        ClaimsPrincipal principal,Guid user,DateTimeOffset when,CancellationToken ct)
    {
        // This existing helper verifies the current authenticated customer's
        // exact national ID + OIDC phone against the roster HMAC. Restrict it
        // further to active link consent, fresh proof, and a non-legacy
        // mobile-bound roster row. A national-only roster entry never qualifies.
        var eligible=await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,principal,user,ct);
        if(eligible.Length==0)return [];
        return await db.Database.SqlQuery<ConsentLink>($"""
            SELECT c."Id",r."OrganizationId",r."Id" AS "RosterId"
            FROM public.organization_beneficiary_account_consents c
            JOIN public.organization_beneficiary_roster r ON r."Id"=c."RosterId"
            JOIN public.customer_profile_national_id p ON p.user_id=c."UserId" AND p.updated_at=c."ProfileUpdatedAtUtc"
            WHERE c."UserId"={user} AND c."RevokedAtUtc" IS NULL AND c."VerifiedUntilUtc">{when}
                AND r."OrganizationId"=ANY({eligible}) AND r."RevokedAtUtc" IS NULL AND r."MobileDigest" IS NOT NULL
            FOR SHARE OF c,r
            """).ToListAsync(ct);
    }

    private static OrganizationPlanAcceptanceEndpoints.PlanTerms? Terms(ChoiceRow row,DateTimeOffset now)
    {
        var details=OrganizationPlanAcceptanceEndpoints.ReadTerms(new OrganizationPlanAcceptanceEndpoints.PlanRow{
            Id=row.PlanVersionId,Title=row.Title,Version=row.Version,BankName=row.BankName,
            InterestTerms=row.InterestTerms,TermMonths=row.TermMonths,StructuredDetailsJson=row.StructuredDetailsJson,CanAccept=true},row.OrganizationId);
        if(details is null)return null;
        // Published typed window is rechecked in Tehran business dates. No
        // credit eligibility, capacity reservation or schedule calculation.
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
        if(!DateOnly.TryParseExact(details.StartsOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var starts)||
           !DateOnly.TryParseExact(details.EndsOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var ends)||today<starts||today>ends)return null;
        return details;
    }
    private static async Task<List<ChoiceRow>> Choices(CharkhooneDbContext db,Guid[] ids,Guid[] rosterIds,bool memberOnly,CancellationToken ct,bool includeCatalog=false)=>
        ids.Length==0?[]:await db.Database.SqlQuery<ChoiceRow>($"""
            SELECT a."Id" AS "AcceptanceId",a."OrganizationId",a."PlanVersionId",a."OrganizationShareBps",
                o."Name" AS "OrganizationName",p."Title",p."Version",b."Name" AS "BankName",p."InterestTerms",p."TermMonths",p."StructuredDetailsJson"
            FROM public.organization_plan_acceptances a
            JOIN public.central_organization_directory o ON o."Id"=a."OrganizationId"
            JOIN public.bank_loan_plan_organizations po ON po."OrganizationId"=a."OrganizationId" AND po."PlanVersionId"=a."PlanVersionId"
            JOIN public.bank_loan_plan_versions p ON p."Id"=a."PlanVersionId"
            JOIN public.central_bank_directory b ON b."BankId"=p."BankId"
            WHERE a."OrganizationId"=ANY({ids}) AND a."RevokedAtUtc" IS NULL AND p."Status"='Published' AND ({includeCatalog} OR NOT p."CatalogOnly")
                AND ((NOT {memberOnly} AND a."RosterId" IS NULL) OR a."RosterId"=ANY({rosterIds}))
                AND p."Scope"='Organizational' AND p."StructuredDetailsJson" IS NOT NULL
            ORDER BY o."Name",p."Title",a."Id" LIMIT 101
            """).ToListAsync(ct);

    private static Task<CaseRow?> Current(CharkhooneDbContext db,Guid application,CancellationToken ct)=>
        db.Database.SqlQuery<CaseRow>($"""
            SELECT s."Id",s."AcceptanceId",s."OrganizationId",s."PlanVersionId",o."Name" AS "OrganizationName",p."Title",p."Version",b."Name" AS "BankName",
                s."OrganizationShareBps",s."TenantShareBps",s."ConsentedAtUtc",s."WithdrawnAtUtc",r."FirstName",r."LastName",
                CASE WHEN s."WithdrawnAtUtc" IS NOT NULL THEN 'Withdrawn'
                    WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" AND c.n=1 THEN 'ContractLinked'
                    WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" THEN 'PlanBound'
                    WHEN a."BankLoanPlanId" IS NULL AND a."BankLoanPlanVersion" IS NULL AND a."Status"='PlanSelectionPending' THEN 'AwaitingStructuredProcessing'
                    ELSE 'ClosedUnbound' END AS "CaseState",
                CASE WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" AND c.n=1 THEN c.status ELSE NULL END AS "ContractStatus",
                (s."BoundAtUtc" IS NULL AND a."BankLoanPlanId" IS NULL AND a."BankLoanPlanVersion" IS NULL
                    AND NOT EXISTS(SELECT 1 FROM public.lease_contracts lc WHERE lc."CreditApplicationId"=a."Id")) AS "CanWithdraw"
            FROM public.organization_case_plan_consents s
            JOIN public.credit_applications a ON a."Id"=s."ApplicationId" AND a."ApplicantUserId"=s."ApplicantUserId"
            JOIN public.central_organization_directory o ON o."Id"=s."OrganizationId"
            JOIN public.organization_beneficiary_roster r ON r."Id"=s."RosterId" AND r."OrganizationId"=s."OrganizationId"
            JOIN public.bank_loan_plan_versions p ON p."Id"=s."PlanVersionId"
            JOIN public.central_bank_directory b ON b."BankId"=p."BankId"
            LEFT JOIN LATERAL (SELECT count(*)::int AS n,min(lc."Status") AS status FROM public.lease_contracts lc
                WHERE lc."CreditApplicationId"=a."Id" AND lc."TenantUserId"=a."ApplicantUserId"
                AND lc."BankLoanPlanId"=p."PlanId" AND lc."BankLoanPlanVersion"=p."Version") c ON true
            WHERE s."ApplicationId"={application} AND s."WithdrawnAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);

    private static object CustomerCase(CaseRow s,bool canBind=false)=>new{s.Id,s.AcceptanceId,s.OrganizationId,s.PlanVersionId,s.OrganizationName,s.Title,s.Version,s.BankName,
        s.OrganizationShareBps,s.TenantShareBps,s.ConsentedAtUtc,s.CaseState,s.ContractStatus,s.CanWithdraw,canBind};

    private static async Task<IResult> ReadOffers(ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Customer(principal,out var subject))return Results.Forbid();
        if(!ReadEnabled(config)||!OrganizationBeneficiaryAccountConsentEndpoints.Enabled(config)||!OrganizationMemberPlanAssignmentEndpoints.Enabled(config)||
           (!config.GetValue<bool>("BankPlanAuthoring:StructuredPublicationEnabled")&&!config.GetValue<bool>("BankPlanAuthoring:CatalogPublicationEnabled")))return Results.NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var user=await db.Users.AsNoTracking().Where(u=>u.OidcSubject==subject).Select(u=>u.Id).SingleOrDefaultAsync(ct);
        if(user==Guid.Empty)return Results.Forbid();
        var now=clock.GetUtcNow();var links=await Links(db,config,matches,principal,user,now,ct);
        var choices=await Choices(db,links.Select(x=>x.OrganizationId).Distinct().ToArray(),links.Select(x=>x.RosterId).Distinct().ToArray(),true,ct,includeCatalog:true);
        if(choices.Count>100)return Results.Conflict();
        var view=choices.Select(x=>(row:x,terms:Terms(x,now))).Where(x=>x.terms is not null).Select(x=>new{
          x.row.AcceptanceId,x.row.OrganizationId,x.row.PlanVersionId,x.row.OrganizationName,x.row.Title,x.row.Version,x.row.BankName,
          x.row.InterestTerms,x.row.TermMonths,x.row.OrganizationShareBps,tenantShareBps=10000-x.row.OrganizationShareBps,details=x.terms}).ToArray();
        await tx.CommitAsync(ct);return Results.Ok(new{choices=view});
    }

    private static async Task<IResult> ReadCustomer(Guid applicationId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Customer(principal,out var subject))return Results.Forbid();if(applicationId==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var application=await LockOwnedApplication(db,applicationId,subject,ct);if(application is null)return Results.NotFound();
        var prior=await Current(db,applicationId,ct);
        if(prior is not null){
            var canBind=CanonicalSelectionEnabled(config)&&Pending(application)&&prior.CaseState=="AwaitingStructuredProcessing"&&prior.CanWithdraw;
            await tx.CommitAsync(ct);return Results.Ok(new{applicationId,current=CustomerCase(prior,canBind),choices=Array.Empty<object>()});
        }
        if(!CaptureEnabled(config))return Results.NotFound();
        if(!Pending(application)){await tx.CommitAsync(ct);return Results.Ok(new{applicationId,current=(object?)null,choices=Array.Empty<object>()});}
        var now=clock.GetUtcNow();var links=await Links(db,config,matches,principal,application.ApplicantUserId,now,ct);
        var choices=await Choices(db,links.Select(x=>x.OrganizationId).Distinct().ToArray(),OrganizationMemberPlanAssignmentEndpoints.Enabled(config)?links.Select(x=>x.RosterId).Distinct().ToArray():Array.Empty<Guid>(),OrganizationMemberPlanAssignmentEndpoints.Enabled(config),ct);
        if(choices.Count>100)return Results.Conflict();
        var view=choices.Select(x=>(row:x,terms:Terms(x,now))).Where(x=>x.terms is not null).Select(x=>new{
            x.row.AcceptanceId,x.row.OrganizationId,x.row.PlanVersionId,x.row.OrganizationName,x.row.Title,x.row.Version,x.row.BankName,
            x.row.InterestTerms,x.row.TermMonths,x.row.OrganizationShareBps,tenantShareBps=10000-x.row.OrganizationShareBps,details=x.terms}).ToArray();
        await tx.CommitAsync(ct);return Results.Ok(new{applicationId,current=(object?)null,choices=view});
    }

    private static async Task<JsonDocument?> Body(HttpRequest req,CancellationToken ct)
    {
        if(!req.HasJsonContentType()||req.ContentLength is >1024)return null;
        if(req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} lim)lim.MaxRequestBodySize=1024;
        try{return await JsonDocument.ParseAsync(req.Body,cancellationToken:ct);}catch(JsonException){return null;}catch(BadHttpRequestException){return null;}
    }
    private static bool ExactFields(JsonElement e,params string[] fields)
    {
        if(e.ValueKind!=JsonValueKind.Object)return false;var seen=new HashSet<string>(StringComparer.Ordinal);
        return e.EnumerateObject().All(v=>fields.Contains(v.Name,StringComparer.Ordinal)&&seen.Add(v.Name))&&seen.Count==fields.Length;
    }
    private static bool GuidField(JsonElement e,string field,out Guid value)
    {value=Guid.Empty;return e.GetProperty(field).ValueKind==JsonValueKind.String&&e.GetProperty(field).TryGetGuid(out value)&&value!=Guid.Empty;}
    private static ChoiceInput? ParseChoice(JsonElement e)
    {
        if(!ExactFields(e,"acceptanceId","organizationId","planVersionId","organizationShareBps","confirm")||e.GetProperty("confirm").ValueKind!=JsonValueKind.True||
            !GuidField(e,"acceptanceId",out var id)||!GuidField(e,"organizationId",out var org)||!GuidField(e,"planVersionId",out var plan)||
            e.GetProperty("organizationShareBps").ValueKind!=JsonValueKind.Number||!e.GetProperty("organizationShareBps").TryGetInt32(out var bps)||bps is <0 or >10000)return null;
        return new(){AcceptanceId=id,OrganizationId=org,PlanVersionId=plan,OrganizationShareBps=bps};
    }

    private static async Task<IResult> Capture(Guid applicationId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Customer(principal,out var subject))return Results.Forbid();if(applicationId==Guid.Empty)return Results.BadRequest();
        using var doc=await Body(request,ct);var input=doc is null?null:ParseChoice(doc.RootElement);if(input is null)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var a=await LockOwnedApplication(db,applicationId,subject,ct);if(a is null)return Results.NotFound();
        var prior=await Current(db,applicationId,ct);
        // Exact replay is historical readback, not a fresh authorization.
        if(prior is not null)return prior.AcceptanceId==input.AcceptanceId&&prior.OrganizationId==input.OrganizationId&&
            prior.PlanVersionId==input.PlanVersionId&&prior.OrganizationShareBps==input.OrganizationShareBps?Results.NoContent():Results.Conflict();
        if(!CaptureEnabled(config))return Results.NotFound();if(!Pending(a))return Results.Conflict();
        var now=clock.GetUtcNow();var links=await Links(db,config,matches,principal,a.ApplicantUserId,now,ct);
        var link=links.SingleOrDefault(x=>x.OrganizationId==input.OrganizationId);if(link is null)return Results.NotFound();
        // Exact published assigned version + accepted split under the existing
        // locking helper; no amount or payer split accepted from browser alone.
        var active=await OrganizationPlanAcceptance.ReadActiveAsync(db,input.PlanVersionId,[input.OrganizationId],ct,lockForConsent:true,rosterId:OrganizationMemberPlanAssignmentEndpoints.Enabled(config)?link.RosterId:null,exactAcceptanceId:input.AcceptanceId,memberOnly:OrganizationMemberPlanAssignmentEndpoints.Enabled(config));
        if(active.Count!=1||active[0].Id!=input.AcceptanceId||active[0].OrganizationShareBps!=input.OrganizationShareBps)return Results.Conflict();
        // Read this exact locked acceptance/version, not an arbitrary bounded
        // options page. Structured terms are valid only for the verified org.
        var row=await db.Database.SqlQuery<ChoiceRow>($"""
            SELECT x."Id" AS "AcceptanceId",x."OrganizationId",x."PlanVersionId",x."OrganizationShareBps",
                o."Name" AS "OrganizationName",p."Title",p."Version",b."Name" AS "BankName",p."InterestTerms",p."TermMonths",p."StructuredDetailsJson"
            FROM public.organization_plan_acceptances x JOIN public.central_organization_directory o ON o."Id"=x."OrganizationId"
            JOIN public.bank_loan_plan_versions p ON p."Id"=x."PlanVersionId" JOIN public.central_bank_directory b ON b."BankId"=p."BankId"
            WHERE x."Id"={input.AcceptanceId} AND x."OrganizationId"={input.OrganizationId} AND x."PlanVersionId"={input.PlanVersionId}
            """).SingleOrDefaultAsync(ct);
        if(row is null||Terms(row,now) is null)return Results.Conflict();
        var id=Guid.NewGuid();var share=active[0].OrganizationShareBps;
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.organization_case_plan_consents
             ("Id","ApplicationId","ApplicantUserId","OrganizationId","PlanVersionId","AcceptanceId","AccountConsentId","RosterId","OrganizationShareBps","TenantShareBps","ConsentedAtUtc")
            VALUES({id},{applicationId},{a.ApplicantUserId},{input.OrganizationId},{input.PlanVersionId},{input.AcceptanceId},{link.Id},{link.RosterId},{share},{10000-share},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(inserted!=1)return Results.Conflict();
        // No canonical plan fields, workflow transitions, contract, financial
        // instructions, or ledger records are mutated here.
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="CreditApplication",AggregateId=applicationId,
            ActorId=$"user:{a.ApplicantUserId:D}",Action="organization_plan_request_consented",Reason=$"organization:{input.OrganizationId:D}:acceptance:{input.AcceptanceId:D}",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }

    public sealed class BindingConsentRow
    {
        public Guid Id { get; set; }
        public Guid OrganizationId { get; set; }
        public Guid PlanVersionId { get; set; }
        public Guid AcceptanceId { get; set; }
        public Guid AccountConsentId { get; set; }
        public Guid RosterId { get; set; }
        public int OrganizationShareBps { get; set; }
        public DateTimeOffset ConsentedAtUtc { get; set; }
        public DateTimeOffset? BoundAtUtc { get; set; }
    }

    // Non-monetary, exact canonical choice only. It is separately disabled
    // until the structured contract and underwriting pipeline can consume it.
    // No quoted amount, credit eligibility, allocation, contract or payment
    // is inferred from consent. Existing consent POST never switches semantics.
    private static async Task<IResult> BindCanonicalSelection(Guid applicationId,Guid selectionId,HttpRequest request,
        ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,
        IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Customer(principal,out var subject))return Results.Forbid();
        if(applicationId==Guid.Empty||selectionId==Guid.Empty)return Results.BadRequest();
        if(!CanonicalSelectionEnabled(config))return Results.NotFound();
        using var doc=await Body(request,ct);
        if(doc is null||!ExactFields(doc.RootElement,"confirm")||doc.RootElement.GetProperty("confirm").ValueKind!=JsonValueKind.True)
            return Results.BadRequest();

        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var app=await LockOwnedApplication(db,applicationId,subject,ct);
        if(app is null)return Results.NotFound();
        var consent=await db.Database.SqlQuery<BindingConsentRow>($"""
            SELECT "Id","OrganizationId","PlanVersionId","AcceptanceId","AccountConsentId","RosterId",
                "OrganizationShareBps","ConsentedAtUtc","BoundAtUtc"
            FROM public.organization_case_plan_consents
            WHERE "Id"={selectionId} AND "ApplicationId"={applicationId} AND "ApplicantUserId"={app.ApplicantUserId}
                AND "WithdrawnAtUtc" IS NULL FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if(consent is null)return Results.NotFound();

        // Pre-existing exact, immutable publication binding is mandatory for a
        // structured choice. Historical replay makes no fresh grant or write.
        var existingPlan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==consent.PlanVersionId,ct);
        if(existingPlan is null||existingPlan.Scope!=BankLoanPlanScope.Organizational||existingPlan.StructuredDetailsJson is null)
            return Results.Conflict();
        if(consent.BoundAtUtc is not null)
        {
            var exact=app.BankLoanPlanId==existingPlan.PlanId&&app.BankLoanPlanVersion==existingPlan.Version&&
                app.Status!=CreditApplicationStatus.PlanSelectionPending&&
                await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS(SELECT 1 FROM public.credit_application_brokerage_bindings
                      WHERE "ApplicationId"={applicationId} AND "PlanVersionId"={consent.PlanVersionId}) AS "Value"
                    """).SingleAsync(ct);
            return exact?Results.NoContent():Results.Conflict();
        }

        if(!Pending(app)||await db.LeaseContracts.AnyAsync(c=>c.CreditApplicationId==applicationId,ct))return Results.Conflict();
        var now=clock.GetUtcNow();
        if(now<consent.ConsentedAtUtc)return Results.Conflict();
        var links=await Links(db,config,matches,principal,app.ApplicantUserId,now,ct);
        if(links.Count(x=>x.OrganizationId==consent.OrganizationId)!=1||
            !links.Any(x=>x.OrganizationId==consent.OrganizationId&&x.Id==consent.AccountConsentId&&x.RosterId==consent.RosterId))
            return Results.Conflict();

        // Bank authoring locks the bank before changing a plan version. Keep
        // that order, then lock the exact acceptance/version and re-read terms.
        var bank=await db.Database.SqlQuery<Guid>($"""
            SELECT d."Id" AS "Value" FROM public.bank_loan_plan_brokerage_bindings b
            JOIN public.central_bank_directory d ON d."Id"=b."BankPartnerId"
            JOIN public.bank_loan_plan_versions p ON p."Id"=b."PlanVersionId" AND p."BankId"=d."BankId"
            WHERE p."Id"={consent.PlanVersionId} FOR UPDATE OF d
            """).SingleOrDefaultAsync(ct);
        if(bank==Guid.Empty)return Results.Conflict();
        var brokerage=await db.Database.SqlQuery<Guid>($"""
            SELECT p."Id" AS "Value" FROM public.bank_loan_plan_brokerage_bindings b
            JOIN public.central_bank_brokerage_relationships r ON r."Id"=b."RelationshipId"
                AND r."BankPartnerId"=b."BankPartnerId" AND r."BrokerageId"=b."BrokerageId" AND r."RevokedAtUtc" IS NULL
            JOIN public.brokerage_partners p ON p."Id"=b."BrokerageId" AND p."IsActive"
            WHERE b."PlanVersionId"={consent.PlanVersionId} AND b."BankPartnerId"={bank} FOR SHARE OF p
            """).SingleOrDefaultAsync(ct);
        if(brokerage==Guid.Empty)return Results.Conflict();
        var active=await OrganizationPlanAcceptance.ReadActiveAsync(db,consent.PlanVersionId,[consent.OrganizationId],ct,lockForConsent:true,rosterId:consent.RosterId,exactAcceptanceId:consent.AcceptanceId);
        if(active.Count!=1||active[0].Id!=consent.AcceptanceId||active[0].OrganizationShareBps!=consent.OrganizationShareBps)
            return Results.Conflict();

        // Locks may have waited across an identity/plan expiry. Revalidate at
        // the actual binding time after taking the bank/brokerage/plan locks.
        var finalNow=clock.GetUtcNow();
        if(finalNow<now)return Results.Conflict();
        now=finalNow;
        var finalLinks=await Links(db,config,matches,principal,app.ApplicantUserId,now,ct);
        if(finalLinks.Count(x=>x.OrganizationId==consent.OrganizationId)!=1||
            !finalLinks.Any(x=>x.OrganizationId==consent.OrganizationId&&x.Id==consent.AccountConsentId&&x.RosterId==consent.RosterId))
            return Results.Conflict();

        var plan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==consent.PlanVersionId,ct);
        if(plan is null||plan.CatalogOnly||plan.Scope!=BankLoanPlanScope.Organizational||plan.Status!=BankLoanPlanStatus.Published||
            Terms(new ChoiceRow{OrganizationId=consent.OrganizationId,PlanVersionId=plan.Id,Title=plan.Title,Version=plan.Version,
                InterestTerms=plan.InterestTerms,TermMonths=plan.TermMonths,StructuredDetailsJson=plan.StructuredDetailsJson},now) is null)
            return Results.Conflict();

        var actor=app.ApplicantUserId.ToString("D");
        const string reason="Applicant explicitly bound the current organization consent to its exact published plan; no credit or monetary approval.";
        var transition=CreditApplicationWorkflow.Restore(app.Status).MoveTo(CreditApplicationStatus.PropertyContractPending,actor,reason,now);
        app.BankLoanPlanId=plan.PlanId;app.BankLoanPlanVersion=plan.Version;app.Status=transition.To;app.UpdatedAtUtc=now;
        db.WorkflowTransitions.Add(new WorkflowTransitionRow{Id=Guid.NewGuid(),AggregateType="CreditApplication",AggregateId=applicationId,
            FromStatus=transition.From.ToString(),ToStatus=transition.To.ToString(),ActorId=actor,Reason=reason,OccurredAtUtc=now});
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="CreditApplication",AggregateId=applicationId,
            ActorId=$"user:{app.ApplicantUserId:D}",Action="organization_plan_canonical_selection_bound",Reason=$"consent:{consent.Id:D}:plan-version:{plan.Id:D}",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);
        // Existing helper rechecks active bank/brokerage relationship and saves
        // the immutable scope-exact accepted relationship inside this same tx.
        if(!await BankPlanBrokerageBinding.CaptureSelectionAsync(db,applicationId,plan.Id,now,ct))return Results.Conflict();
        if(await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.organization_case_plan_consents SET "BoundAtUtc"={now}
            WHERE "Id"={consent.Id} AND "ApplicationId"={applicationId} AND "BoundAtUtc" IS NULL AND "WithdrawnAtUtc" IS NULL
            """,ct)!=1)return Results.Conflict();
        // Non-financial notification only; never use the legacy public-plan
        // event to trigger an incompatible structured provider pipeline.
        db.OutboxMessages.Add(new OutboxMessageRow{Id=Guid.NewGuid(),OccurredAtUtc=now,Type="credit-application.organization-plan-bound.v1",
            PayloadJson=JsonSerializer.Serialize(new{applicationId,consentId=consent.Id,planVersionId=plan.Id,fromStatus=transition.From.ToString(),toStatus=transition.To.ToString(),occurredAtUtc=now})});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }

    private static async Task<IResult> Withdraw(Guid applicationId,Guid selectionId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Customer(principal,out var subject))return Results.Forbid();
        if(applicationId==Guid.Empty||selectionId==Guid.Empty)return Results.BadRequest();
        using var doc=await Body(request,ct);if(doc is null||!ExactFields(doc.RootElement,"confirm")||doc.RootElement.GetProperty("confirm").ValueKind!=JsonValueKind.True)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var a=await LockOwnedApplication(db,applicationId,subject,ct);if(a is null)return Results.NotFound();
        var current=await Current(db,applicationId,ct);
        if(current is null||current.Id!=selectionId){
            var withdrawn=await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM public.organization_case_plan_consents WHERE "Id"={selectionId} AND "ApplicationId"={applicationId}
                    AND "ApplicantUserId"={a.ApplicantUserId} AND "WithdrawnAtUtc" IS NOT NULL) AS "Value"
                """).SingleAsync(ct);return withdrawn?Results.NoContent():Results.NotFound();
        }
        if(!current.CanWithdraw)return Results.Conflict();
        var now=clock.GetUtcNow();
        if(await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.organization_case_plan_consents SET "WithdrawnAtUtc"={now}
            WHERE "Id"={selectionId} AND "ApplicationId"={applicationId} AND "ApplicantUserId"={a.ApplicantUserId} AND "WithdrawnAtUtc" IS NULL AND "BoundAtUtc" IS NULL
            """,ct)!=1)return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="CreditApplication",AggregateId=applicationId,
            ActorId=$"user:{a.ApplicantUserId:D}",Action="organization_plan_request_withdrawn",Reason="customer_withdrew_pending_organization_request",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }

    private static Task<IResult> ReadCases(Guid partnerId,int? page,Guid? memberId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadCasesCore(partnerId,page,memberId,principal,http,config,db,ct,false);
    private static Task<IResult> ExportCases(Guid partnerId,Guid? memberId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadCasesCore(partnerId,1,memberId,principal,http,config,db,ct,true);
    private static async Task<IResult> ReadCasesCore(Guid partnerId,int? page,Guid? memberId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct,bool export)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!ReadEnabled(config))return Results.NotFound();
        if(principal.HasClaim("charkhoone_roles","customer")||OrganizationPlanAcceptanceEndpoints.VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        var n=page??1;var size=export?10000:25;if(partnerId==Guid.Empty||memberId==Guid.Empty||n is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await OrganizationPlanAcceptanceEndpoints.LockOrg(db,partnerId,ct)==Guid.Empty||
            await OrganizationPlanAcceptanceEndpoints.Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        // A member reference is only an exact roster row in this organization,
        // never a customer, national ID, phone or person-name search.
        if(memberId is { } member && !await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster
                WHERE "Id"={member} AND "OrganizationId"={partnerId}) AS "Value"
            """).SingleAsync(ct))return Results.NotFound();
        // Case consent is a distinct disclosure; no joining unrelated customer
        // cases by account, phone, national ID or merely published allowances.
        // Withdrawn requests never expose later unrelated public-case progress.
        var rows=await db.Database.SqlQuery<CaseRow>($"""
            SELECT s."Id",s."AcceptanceId",s."OrganizationId",s."PlanVersionId",o."Name" AS "OrganizationName",p."Title",p."Version",b."Name" AS "BankName",
                s."OrganizationShareBps",s."TenantShareBps",s."ConsentedAtUtc",s."WithdrawnAtUtc",r."FirstName",r."LastName",
                CASE WHEN s."WithdrawnAtUtc" IS NOT NULL THEN 'Withdrawn'
                    WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" AND c.n=1 THEN 'ContractLinked'
                    WHEN s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" THEN 'PlanBound'
                    WHEN a."BankLoanPlanId" IS NULL AND a."BankLoanPlanVersion" IS NULL AND a."Status"='PlanSelectionPending' THEN 'AwaitingStructuredProcessing'
                    ELSE 'ClosedUnbound' END AS "CaseState",
                CASE WHEN s."WithdrawnAtUtc" IS NULL AND s."BoundAtUtc" IS NOT NULL AND a."BankLoanPlanId"=p."PlanId" AND a."BankLoanPlanVersion"=p."Version" AND c.n=1 THEN c.status ELSE NULL END AS "ContractStatus",
                false AS "CanWithdraw"
            FROM public.organization_case_plan_consents s
            JOIN public.credit_applications a ON a."Id"=s."ApplicationId" AND a."ApplicantUserId"=s."ApplicantUserId"
            JOIN public.central_organization_directory o ON o."Id"=s."OrganizationId"
            JOIN public.organization_beneficiary_roster r ON r."Id"=s."RosterId" AND r."OrganizationId"=s."OrganizationId"
            JOIN public.bank_loan_plan_versions p ON p."Id"=s."PlanVersionId"
            JOIN public.central_bank_directory b ON b."BankId"=p."BankId"
            LEFT JOIN LATERAL (SELECT count(*)::int AS n,min(lc."Status") AS status FROM public.lease_contracts lc
                WHERE lc."CreditApplicationId"=a."Id" AND lc."TenantUserId"=a."ApplicantUserId"
                AND lc."BankLoanPlanId"=p."PlanId" AND lc."BankLoanPlanVersion"=p."Version") c ON true
            WHERE s."OrganizationId"={partnerId}
                AND (NOT {memberId.HasValue} OR s."RosterId"={memberId.GetValueOrDefault()})
            ORDER BY s."ConsentedAtUtc" DESC,s."Id" OFFSET {(n-1)*size} LIMIT {size+1}
            """).ToListAsync(ct);
        if(export&&rows.Count>size)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{organizationId=partnerId,memberId,page=n,pageSize=size,hasMore=rows.Count>size,
            items=rows.Take(size).Select(x=>new{x.Id,x.FirstName,x.LastName,x.Title,x.Version,x.BankName,x.OrganizationShareBps,x.TenantShareBps,
                x.ConsentedAtUtc,x.CaseState,x.ContractStatus})});
    }
}
