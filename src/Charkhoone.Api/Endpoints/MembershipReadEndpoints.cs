using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Payments;

namespace Charkhoone.Api.Endpoints;

internal static class MembershipReadEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        var group=api.MapGroup("/mobile/membership").RequireAuthorization();
        group.MapGet("/plans",PlansAsync);
        group.MapGet("/purchases",PurchasesAsync);
        group.MapPost("/purchases/prepare",PrepareAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        group.MapPost("/purchases/{id:guid}/use",UseAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private static Task<Guid?> ResolveAsync(ClaimsPrincipal principal,IUserIdentityLookup users,CancellationToken ct)=>
        principal.FindFirstValue("sub") is {Length:>0} subject?users.FindInternalUserIdAsync(subject,ct):Task.FromResult<Guid?>(null);

    private static async Task<IResult> PlansAsync(int? page,ClaimsPrincipal principal,IUserIdentityLookup users,
        IConfiguration config,EfMembershipReadService service,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="private, no-store";
        if(!config.GetValue<bool>("AdminCatalog:Enabled"))return Results.NotFound();
        if(await ResolveAsync(principal,users,ct) is null)return Results.Forbid();
        var number=page??1;if(number is <1 or >10000)return Results.BadRequest();
        var rows=await service.PublishedAsync(number,ct);
        return Results.Ok(new {page=number,hasMore=rows.Count>25,items=rows.Take(25)});
    }

    private static async Task<IResult> PurchasesAsync(int? page,ClaimsPrincipal principal,IUserIdentityLookup users,
        IConfiguration config,EfMembershipReadService service,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="private, no-store";
        if(!config.GetValue<bool>("AdminCatalog:Enabled"))return Results.NotFound();
        if(await ResolveAsync(principal,users,ct) is not {} tenant)return Results.Forbid();
        var number=page??1;if(number is <1 or >10000)return Results.BadRequest();
        var rows=await service.PurchasesAsync(tenant,number,ct);
        return Results.Ok(new {page=number,hasMore=rows.Count>25,usageEnabled=config.GetValue<bool>("MembershipUsage:Enabled"),items=rows.Take(25)});
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PrepareWrite(Guid ApplicationId,Guid PlanId,int Revision,bool Confirm);
    private static async Task<IResult> PrepareAsync(PrepareWrite input,ClaimsPrincipal principal,IUserIdentityLookup users,
        IConfiguration config,CharkhooneDbContext db,EfCustomerRevenuePostingService service,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="private, no-store";
        if(!config.GetValue<bool>("AdminCatalog:Enabled"))return Results.NotFound();
        if(await ResolveAsync(principal,users,ct) is not {} tenant)return Results.Forbid();
        if(!input.Confirm||input.ApplicationId==Guid.Empty||input.PlanId==Guid.Empty||input.Revision<1)return Results.BadRequest();
        var application=await db.CreditApplications.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==input.ApplicationId&&x.ApplicantUserId==tenant,ct);
        if(application?.Status!=CreditApplicationStatus.ApprovedFunded)return Results.Conflict(new {code="bank_approval_required"});
        var allocation=await db.FundingAllocations.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==application.Id,ct);
        var approval=await db.BankApprovals.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==application.Id,ct);
        if(allocation is null||approval?.Status!="Approved"||approval.ApprovedLoanRial!=allocation.BankApprovedLoanRial||allocation.BankApprovedLoanRial<=0)return Results.Conflict(new {code="bank_approval_required"});
        var plan=await db.Database.SqlQuery<EfMembershipReadService.PublishedPlan>($"""SELECT "Id","Revision","Name","Uses","CapRial"::text AS "CapRial","FeeRial"::text AS "FeeRial" FROM membership_plan_catalog WHERE "Id"={input.PlanId} AND "Revision"={input.Revision} AND "Status"='Published'""").SingleOrDefaultAsync(ct);
        if(plan is null||!decimal.TryParse(plan.CapRial,NumberStyles.Number,CultureInfo.InvariantCulture,out var cap)||cap<allocation.BankApprovedLoanRial)return Results.Conflict(new {code="membership_plan_not_eligible"});
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes($"membership-selection:v1:{tenant:D}:{application.Id:D}:{input.PlanId:D}:{input.Revision}"));
        var id=new Guid(digest.AsSpan(0,16));
        var purchase=await service.CapturePurchaseAsync(id,tenant,input.PlanId,input.Revision,clock.GetUtcNow(),ct);
        if(purchase is null||purchase.CapRial<allocation.BankApprovedLoanRial)return Results.Conflict();
        // No payment intent, receipt or membership entitlement is fabricated.
        return Results.Ok(new {purchaseId=purchase.Id,planId=purchase.PlanId,revision=purchase.PlanRevision,feeRial=purchase.FeeRial.ToString("0",CultureInfo.InvariantCulture),paymentAvailable=false});
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record UseWrite(Guid ApplicationId);
    private static async Task<IResult> UseAsync(Guid id,UseWrite input,ClaimsPrincipal principal,IUserIdentityLookup users,
        IConfiguration config,EfMembershipUsageService service,TimeProvider clock,CancellationToken ct)
    {
        if(!config.GetValue<bool>("AdminCatalog:Enabled")||!config.GetValue<bool>("MembershipUsage:Enabled"))return Results.NotFound();
        if(await ResolveAsync(principal,users,ct) is not {} tenant)return Results.Forbid();
        if(id==Guid.Empty||input.ApplicationId==Guid.Empty)return Results.BadRequest();
        var result=await service.UseAsync(tenant,id,input.ApplicationId,clock.GetUtcNow(),ct);
        return result.Outcome switch
        {
            MembershipUsageOutcome.Used or MembershipUsageOutcome.Existing=>Results.Ok(new {outcome=result.Outcome.ToString(),result.UsageId,result.RemainingUses}),
            MembershipUsageOutcome.NotFound=>Results.NotFound(),
            _=>Results.Conflict(new {code=result.Outcome.ToString()})
        };
    }
}
