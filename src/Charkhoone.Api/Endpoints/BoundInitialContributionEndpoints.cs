using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace Charkhoone.Api.Endpoints;

public static class BoundInitialContributionEndpoints
{
    public static RouteGroupBuilder MapBoundInitialContributionEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/credit-applications/{applicationId:guid}/bound-membership-readiness",MembershipReadiness).RequireAuthorization();
        var tenant=api.MapGroup("/credit-applications/{applicationId:guid}/tenant-contribution-payment-request")
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        tenant.MapGet("",(Guid applicationId,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfBankManualReview review,
            IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)=>Tenant(applicationId,p,users,db,review,config,clock,http,false,ct));
        tenant.MapPost("",(Guid applicationId,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfBankManualReview review,
            IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)=>Tenant(applicationId,p,users,db,review,config,clock,http,true,ct));
        var admin=api.MapGroup("/admin/funding-allocations/{allocationId:guid}/initial-brokerage-placement")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("",(Guid allocationId,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfBankManualReview review,
            IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)=>Admin(allocationId,p,users,db,review,config,clock,http,false,ct));
        admin.MapPost("",(Guid allocationId,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfBankManualReview review,
            IConfiguration config,TimeProvider clock,HttpContext http,CancellationToken ct)=>Admin(allocationId,p,users,db,review,config,clock,http,true,ct));
        return api;
    }
    private static async Task<IResult> MembershipReadiness(Guid applicationId,ClaimsPrincipal p,IUserIdentityLookup users,
        CharkhooneDbContext db,EfBankManualReview review,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!BoundInitialContributionPolicy.Enabled(config))return Results.NotFound();
        if(p.FindAll("sub").Count()!=1||!p.HasClaim("charkhoone_roles","customer")||p.FindAll("charkhoone_roles").Any(x=>x.Value!="customer")||
            p.FindFirstValue("sub") is not {Length:>0 and <=256} subject||await users.FindInternalUserIdAsync(subject,ct) is not {} actor)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var selected=await BoundInitialContributionPolicy.ReadApprovedCaseAsync(db,config,review,applicationId,actor,ct);
        if(selected is null)return Results.NotFound();
        await tx.CommitAsync(ct);
        return Results.Ok(new{applicationId,allocationId=selected.Allocation.Id,
            approvedLoanRial=selected.Allocation.BankApprovedLoanRial.ToString("0",CultureInfo.InvariantCulture),
            tenantContributionRial=selected.Allocation.TenantContributionRial.ToString("0",CultureInfo.InvariantCulture)});
    }
    private static async Task<IResult> Tenant(Guid app,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfBankManualReview review,
        IConfiguration config,TimeProvider clock,HttpContext http,bool request,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!BoundInitialContributionPolicy.Enabled(config))return Results.NotFound();
        if(p.FindAll("sub").Count()!=1||!p.HasClaim("charkhoone_roles","customer")||p.FindAll("charkhoone_roles").Any(x=>x.Value!="customer")||
            p.FindFirstValue("sub") is not {Length:>0 and <=256} subject||await users.FindInternalUserIdAsync(subject,ct) is not {} actor)return Results.Forbid();
        if(app==Guid.Empty||request&&http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        var result=await new EfBoundInitialContributionRequests(db,config,review,clock).ReadOrRequestAsync(app,actor,false,request,ct);
        return result is null?Results.NotFound():Results.Ok(result);
    }
    private static async Task<IResult> Admin(Guid allocation,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,EfBankManualReview review,
        IConfiguration config,TimeProvider clock,HttpContext http,bool request,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!BoundInitialContributionPolicy.Enabled(config))return Results.NotFound();
        if(!PlatformAdminRole.IsAssigned(p)||p.FindAll("sub").Count()!=1||p.FindFirstValue("sub") is not {Length:>0 and <=256} subject||
            await users.FindInternalUserIdAsync(subject,ct) is not {} actor)return Results.Forbid();
        if(allocation==Guid.Empty||request&&http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        var app=await db.FundingAllocations.AsNoTracking().Where(f=>f.Id==allocation).Select(f=>f.CreditApplicationId).SingleOrDefaultAsync(ct);
        if(app==Guid.Empty)return Results.NotFound();
        var result=await new EfBoundInitialContributionRequests(db,config,review,clock).ReadOrRequestAsync(app,actor,true,request,ct);
        return result is null?Results.NotFound():Results.Ok(result);
    }
}
