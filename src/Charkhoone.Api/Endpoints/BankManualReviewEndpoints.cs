using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class BankManualReviewEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record DecisionInput(string? Revision,string? Decision,string? ApprovedLoanRial,string? DecisionReference);

    private sealed record Manager(Guid UserId,string Subject,string Phone);
    private static Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)=>
        p.Identity?.IsAuthenticated==true && p.FindFirstValue("sub") is {Length:>0} subject
          ? users.FindInternalUserIdAsync(subject,ct):Task.FromResult<Guid?>(null);
    private static async Task<Manager?> ReadManager(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!p.HasClaim("charkhoone_roles","bank-staff")||
           !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
           p.FindFirstValue("phone_number") is not {Length:11} phone||!phone.StartsWith("09",StringComparison.Ordinal)||
           !phone.All(char.IsAsciiDigit)||p.FindFirstValue("sub") is not {Length:>0} subject||
           !Guid.TryParseExact(subject,"D",out var key)||key==Guid.Empty||key.ToString("D")!=subject||
           await Actor(p,users,ct) is not {} actor)return null;
        return new(actor,subject,phone);
    }

    private static bool GrantEnabled(IConfiguration c)=>c.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")&&
      c.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled")&&c.GetValue<bool>("BankManualReview:GrantAdministrationEnabled");
    private static void NoStore(HttpContext http)=>http.Response.Headers.CacheControl="no-store";

    public static RouteGroupBuilder MapBankManualReviewEndpoints(this RouteGroupBuilder api)
    {
        var admin=api.MapGroup("/admin/banks/{partnerId:guid}/manager-nominations/{nominationId:guid}/manual-review-grant")
          .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("",ReadGrant);
        admin.MapPut("",(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,EfBankManualReview review,IConfiguration cfg,TimeProvider clock,CancellationToken ct)=>
            MutateGrant(partnerId,nominationId,request,p,users,review,cfg,clock,false,ct));
        admin.MapPost("/revoke",(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,EfBankManualReview review,IConfiguration cfg,TimeProvider clock,CancellationToken ct)=>
            MutateGrant(partnerId,nominationId,request,p,users,review,cfg,clock,true,ct));
        var bank=api.MapGroup("/partners/banks/{partnerId:guid}/manual-review").RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        // No operational decision surface before an approved, consent-bound
        // human bank-facing correlation contract exists. Do not bind a body or
        // expose candidate queue records in this release.
        bank.MapGet("",Blocked);
        bank.MapPut("/{approvalId:guid}/decision",Blocked);
        return api;
    }

    private static async Task<IResult> ReadGrant(Guid partnerId,Guid nominationId,ClaimsPrincipal p,IUserIdentityLookup users,
      EfBankManualReview review,IConfiguration cfg,HttpContext http,CancellationToken ct)
    {
        NoStore(http);if(!GrantEnabled(cfg))return Results.NotFound();
        if(await Actor(p,users,ct) is null)return Results.Forbid();
        if(partnerId==Guid.Empty||nominationId==Guid.Empty)return Results.BadRequest();
        var grant=await review.ReadGrantAsync(partnerId,nominationId,ct);
        // Subject remains internal, even for this admin representation.
        return grant is null?Results.NotFound():Results.Ok(new{grant.NominationId,grant.UserId,grant.BankId,grant.AuthorizedAtUtc,grant.RevokedAtUtc});
    }
    private static async Task<IResult> MutateGrant(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,
      EfBankManualReview review,IConfiguration cfg,TimeProvider clock,bool revoke,CancellationToken ct)
    {
        NoStore(request.HttpContext);if(!GrantEnabled(cfg))return Results.NotFound();
        if(await Actor(p,users,ct) is not {} actor)return Results.Forbid();
        if(partnerId==Guid.Empty||nominationId==Guid.Empty||request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)
            return Results.BadRequest();
        var result=revoke?await review.RevokeAsync(partnerId,nominationId,actor,clock.GetUtcNow(),ct):
          await review.AuthorizeAsync(partnerId,nominationId,actor,clock.GetUtcNow(),ct);
        return result switch{NominationOutcome.Created or NominationOutcome.Existing=>Results.NoContent(),
          NominationOutcome.NotFound=>Results.NotFound(),_=>Results.Conflict()};
    }
    private static IResult Blocked(HttpContext http){NoStore(http);return Results.NotFound();}

    // Unmapped candidate handlers retained for review; domain methods are
    // exercised in isolated integration tests, not reachable via HTTP.
    private static async Task<IResult> ReadQueue(Guid partnerId,int? page,int? pageSize,ClaimsPrincipal p,IUserIdentityLookup users,
      EfBankManualReview review,IConfiguration cfg,HttpContext http,CancellationToken ct)
    {
        NoStore(http);if(!EfBankManualReview.OperationalDecisionsReady()||!EfBankManualReview.Enabled(cfg))return Results.NotFound();
        if(await ReadManager(p,users,ct) is not {} m)return Results.Forbid();
        int number=page??1,size=pageSize??20;
        if(partnerId==Guid.Empty||number<1||number>10000||size<1||size>25)return Results.BadRequest();
        var result=await review.ReadQueueAsync(partnerId,m.UserId,m.Subject,m.Phone,number,size,ct);
        return result is null?Results.NotFound():Results.Ok(result);
    }
    private static async Task<IResult> Decide(Guid partnerId,Guid approvalId,DecisionInput input,ClaimsPrincipal p,IUserIdentityLookup users,
      EfBankManualReview review,IConfiguration cfg,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        NoStore(http);if(!EfBankManualReview.OperationalDecisionsReady()||!EfBankManualReview.Enabled(cfg))return Results.NotFound();
        if(await ReadManager(p,users,ct) is not {} m)return Results.Forbid();
        if(partnerId==Guid.Empty||approvalId==Guid.Empty||input.Revision is null||input.Decision is null||input.DecisionReference is null)
            return Results.BadRequest();
        var result=await review.DecideAsync(partnerId,m.UserId,m.Subject,m.Phone,approvalId,input.Revision,input.Decision,
            input.ApprovedLoanRial,input.DecisionReference,clock.GetUtcNow(),ct);
        return result switch{ManualBankDecisionOutcome.Recorded or ManualBankDecisionOutcome.Existing=>Results.Ok(new {state="DecisionRecorded"}),
          ManualBankDecisionOutcome.NotFound=>Results.NotFound(),ManualBankDecisionOutcome.Invalid=>Results.BadRequest(),_=>Results.Conflict()};
    }
}
