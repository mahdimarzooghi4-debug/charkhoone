using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.BankFunding;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class BankFundingPaymentRequestEndpoints
{
    public static RouteGroupBuilder MapBankFundingPaymentRequestEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/partners/banks/{partnerId:guid}/manual-review/{approvalId:guid}/funding-payment-request")
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("", (Guid partnerId, Guid approvalId, ClaimsPrincipal principal, IUserIdentityLookup users, CharkhooneDbContext db,
            EfBankManualReview review, IConfiguration config, TimeProvider clock, HttpContext http, CancellationToken ct) =>
                ReadOrRequest(partnerId, approvalId, principal, users, db, review, config, clock, http, false, ct));
        route.MapPost("", (Guid partnerId, Guid approvalId, ClaimsPrincipal principal, IUserIdentityLookup users, CharkhooneDbContext db,
            EfBankManualReview review, IConfiguration config, TimeProvider clock, HttpContext http, CancellationToken ct) =>
                ReadOrRequest(partnerId, approvalId, principal, users, db, review, config, clock, http, true, ct));
        return api;
    }
    private static async Task<IResult> ReadOrRequest(Guid partnerId, Guid approvalId, ClaimsPrincipal principal, IUserIdentityLookup users,
        CharkhooneDbContext db, EfBankManualReview review, IConfiguration config, TimeProvider clock, HttpContext http, bool request, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (!EfBankFundingPaymentRequests.Enabled(config) || !review.OperationalDecisionsReady()) return Results.NotFound();
        if (principal.Identity?.IsAuthenticated != true || principal.FindAll("charkhoone_roles").Count() != 1
            || !principal.HasClaim("charkhoone_roles", "bank-staff") || principal.FindAll("sub").Count() != 1
            || principal.FindAll("phone_number").Count() != 1 || principal.FindAll("phone_number_verified").Count() != 1
            || !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase)
            || principal.FindFirstValue("sub") is not {} subject || !Guid.TryParseExact(subject,"D",out var sid) || sid == Guid.Empty || sid.ToString("D") != subject
            || principal.FindFirstValue("phone_number") is not {Length:11} phone || !phone.StartsWith("09",StringComparison.Ordinal)
            || !phone.All(char.IsAsciiDigit) || await users.FindInternalUserIdAsync(subject,ct) is not {} user) return Results.Forbid();
        if (partnerId == Guid.Empty || approvalId == Guid.Empty
            || request && http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Results.BadRequest();
        var result = await new EfBankFundingPaymentRequests(db,review,config,clock).ReadOrRequestAsync(partnerId,approvalId,user,subject,phone,request,ct);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }
}
