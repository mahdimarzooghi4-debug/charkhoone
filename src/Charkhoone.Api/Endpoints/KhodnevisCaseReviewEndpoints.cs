using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Contracts;

namespace Charkhoone.Api.Endpoints;

public static class KhodnevisCaseReviewEndpoints
{
    public static RouteGroupBuilder MapKhodnevisCaseReviewEndpoints(this RouteGroupBuilder api)
    {
        var borrower = api.MapGroup("/credit-applications/{caseId:guid}/khodnevis-code").RequireAuthorization();
        borrower.MapPost("", SubmitAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        borrower.MapGet("", ReadOwnAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);

        var bank = api.MapGroup("/banks/{bankId}/credit-applications/{caseId:guid}/khodnevis-review")
            .RequireAuthorization();
        bank.MapPost("/assign", AssignAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        bank.MapGet("", ReadAssignedAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        bank.MapPost("", RecordAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        return api;
    }

    private sealed record SubmitCode(string? TrackingCode, bool Confirm);
    private sealed record AssignAnalyst(string? AnalystSubject);
    private sealed record RecordResult(string? TrackingCode, bool CheckedOfficialInquiry, string? Source, string? Decision, string? Reason, int ReviewRevision);

    private static async Task<IResult> SubmitAsync(Guid caseId, SubmitCode request, ClaimsPrincipal principal,
        IUserIdentityLookup users, KhodnevisCaseReviewOptions options, EfKhodnevisCaseReviewService cases,
        HttpContext context, TimeProvider time, CancellationToken ct)
    {
        DisableCaching(context);
        if (!options.Enabled) return Results.NotFound();
        if (await ResolveAsync(principal, users, ct) is not { } applicant) return Results.Forbid();
        return ToResponse(await cases.SubmitAsync(caseId, applicant, request.TrackingCode, request.Confirm,
            time.GetUtcNow(), ct));
    }

    private static async Task<IResult> ReadOwnAsync(Guid caseId, ClaimsPrincipal principal,
        IUserIdentityLookup users, KhodnevisCaseReviewOptions options, EfKhodnevisCaseReviewService cases,
        HttpContext context, CancellationToken ct)
    {
        DisableCaching(context);
        if (!options.Enabled) return Results.NotFound();
        if (await ResolveAsync(principal, users, ct) is not { } applicant) return Results.Forbid();
        return ToResponse(await cases.ReadOwnAsync(caseId, applicant, ct));
    }

    private static async Task<IResult> AssignAsync(Guid caseId, string bankId, AssignAnalyst request,
        ClaimsPrincipal principal, IUserIdentityLookup users, KhodnevisCaseReviewOptions options,
        EfKhodnevisCaseReviewService cases, HttpContext context, TimeProvider time, CancellationToken ct)
    {
        DisableCaching(context);
        if (!options.Enabled) return Results.NotFound();
        if (!options.MayAct(principal, bankId, KhodnevisCaseReviewOptions.Supervisor)
            || await ResolveAsync(principal, users, ct) is not { } supervisor)
            return Results.Forbid();
        if (request.AnalystSubject is not { } subject
            || !options.IsAllowed(subject, bankId, KhodnevisCaseReviewOptions.Analyst)
            || await users.FindInternalUserIdAsync(subject, ct) is not { } analyst)
            return Results.BadRequest(new { code = "khodnevis_assignment_invalid" });
        return ToResponse(await cases.AssignAsync(caseId, bankId, supervisor, analyst, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> ReadAssignedAsync(Guid caseId, string bankId, ClaimsPrincipal principal,
        IUserIdentityLookup users, KhodnevisCaseReviewOptions options, EfKhodnevisCaseReviewService cases,
        HttpContext context, CancellationToken ct)
    {
        DisableCaching(context);
        if (!options.Enabled) return Results.NotFound();
        if (!options.MayAct(principal, bankId, KhodnevisCaseReviewOptions.Analyst)
            || await ResolveAsync(principal, users, ct) is not { } analyst)
            return Results.Forbid();
        return ToResponse(await cases.ReadAssignedAsync(caseId, bankId, analyst, ct));
    }

    private static async Task<IResult> RecordAsync(Guid caseId, string bankId, RecordResult request,
        ClaimsPrincipal principal, IUserIdentityLookup users, KhodnevisCaseReviewOptions options,
        EfKhodnevisCaseReviewService cases, HttpContext context, TimeProvider time, CancellationToken ct)
    {
        DisableCaching(context);
        if (!options.Enabled) return Results.NotFound();
        if (!options.MayAct(principal, bankId, KhodnevisCaseReviewOptions.Analyst)
            || await ResolveAsync(principal, users, ct) is not { } analyst)
            return Results.Forbid();
        return ToResponse(await cases.RecordAsync(caseId, bankId, analyst, request.TrackingCode,
            request.CheckedOfficialInquiry, request.Source, request.Decision, request.Reason, request.ReviewRevision, time.GetUtcNow(), ct));
    }

    private static Task<Guid?> ResolveAsync(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct)
            : Task.FromResult<Guid?>(null);

    private static void DisableCaching(HttpContext context)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private static IResult ToResponse(KhodnevisCaseResult outcome) => outcome.Outcome switch
    {
        KhodnevisCaseOutcome.Ok when outcome.Review is not null => Results.Ok(outcome.Review),
        KhodnevisCaseOutcome.Ok => Results.NoContent(),
        KhodnevisCaseOutcome.NotFound => Results.NotFound(new { code = "khodnevis_case_not_found" }),
        KhodnevisCaseOutcome.InvalidInput => Results.BadRequest(new { code = "khodnevis_case_input_invalid" }),
        _ => Results.Conflict(new { code = "khodnevis_case_unavailable" }),
    };
}
