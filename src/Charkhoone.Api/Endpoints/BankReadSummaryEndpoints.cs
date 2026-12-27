using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class BankReadSummaryEndpoints
{
    public static RouteGroupBuilder MapBankReadSummaryEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/banks/{partnerId:guid}/manager-nominations/{nominationId:guid}")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        MapGrant(admin.MapGroup("/read-summary-grant"), BankReadCapability.Summary);
        MapGrant(admin.MapGroup("/request-reference-grant"), BankReadCapability.RequestReferences);
        var bank = api.MapGroup("/partners/banks").RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        bank.MapGet("/accessible", ReadAccessible);
        bank.MapGet("/{partnerId:guid}/read-summary", ReadSummary);
        bank.MapGet("/{partnerId:guid}/request-references", ReadRequests);
        bank.MapGet("/{partnerId:guid}/read-summary/export", ExportSummary);
        bank.MapGet("/{partnerId:guid}/request-references/export", ExportRequests);
        return api;
    }

    private static void MapGrant(RouteGroupBuilder group, BankReadCapability capability)
    {
        group.MapPut("", (Guid partnerId, Guid nominationId, HttpRequest request, ClaimsPrincipal principal,
            IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, TimeProvider time, CancellationToken ct) =>
            Mutate(partnerId, nominationId, request, principal, users, service, config, time, capability, false, ct));
        group.MapGet("", (Guid partnerId, Guid nominationId, ClaimsPrincipal principal, IUserIdentityLookup users,
            EfBankReadSummary service, IConfiguration config, CancellationToken ct) =>
            ReadGrant(partnerId, nominationId, principal, users, service, config, capability, ct));
        group.MapPost("/revoke", (Guid partnerId, Guid nominationId, HttpRequest request, ClaimsPrincipal principal,
            IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, TimeProvider time, CancellationToken ct) =>
            Mutate(partnerId, nominationId, request, principal, users, service, config, time, capability, true, ct));
    }

    private static bool Enabled(IConfiguration config, string flag) =>
        config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled") &&
        config.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled") &&
        config.GetValue<bool>($"BankReadSummary:{flag}");

    private static string AdminFlag(BankReadCapability capability) =>
        capability == BankReadCapability.Summary ? "GrantAdministrationEnabled" : "RequestGrantAdministrationEnabled";

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private sealed record Reader(Guid UserId, string Subject, string Phone);
    private static async Task<Reader?> ReadActor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct)
    {
        if (!principal.HasClaim("charkhoone_roles", "bank-staff") ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            principal.FindFirstValue("phone_number") is not { Length: 11 } phone ||
            !phone.StartsWith("09", StringComparison.Ordinal) || !phone.All(char.IsAsciiDigit) ||
            principal.FindFirstValue("sub") is not { Length: > 0 } subject ||
            !Guid.TryParseExact(subject, "D", out var key) || key == Guid.Empty || key.ToString("D") != subject ||
            await Actor(principal, users, ct) is not { } actor) return null;
        return new(actor, subject, phone);
    }

    private static async Task<IResult> Mutate(Guid partnerId, Guid nominationId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config,
        TimeProvider time, BankReadCapability capability, bool revoke, CancellationToken ct)
    {
        if (!Enabled(config, AdminFlag(capability))) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partnerId == Guid.Empty || nominationId == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest();
        var outcome = revoke
            ? await service.RevokeAsync(partnerId, nominationId, capability, actor, time.GetUtcNow(), ct)
            : await service.AuthorizeAsync(partnerId, nominationId, capability, actor, time.GetUtcNow(), ct);
        return outcome switch
        {
            NominationOutcome.Created or NominationOutcome.Existing => Results.NoContent(),
            NominationOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(new { code = "bank_read_grant_conflict" })
        };
    }

    private static async Task<IResult> ReadGrant(Guid partnerId, Guid nominationId, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, BankReadCapability capability, CancellationToken ct)
    {
        if (!Enabled(config, AdminFlag(capability))) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (partnerId == Guid.Empty || nominationId == Guid.Empty) return Results.BadRequest();
        var grant = await service.ReadGrantAsync(partnerId, nominationId, capability, ct);
        return grant is null ? Results.NotFound() : Results.Ok(grant);
    }

    private static async Task<IResult> ReadAccessible(ClaimsPrincipal principal, IUserIdentityLookup users,
        EfBankReadSummary service, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(config, "RuntimeEnabled")) return Results.NotFound();
        if (await ReadActor(principal, users, ct) is not { } actor) return Results.Forbid();
        var items = await service.ReadAccessibleAsync(actor.UserId, actor.Subject, actor.Phone, ct);
        return Results.Ok(items);
    }

    private static async Task<IResult> ReadSummary(Guid partnerId, int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(config, "RuntimeEnabled")) return Results.NotFound();
        if (await ReadActor(principal, users, ct) is not { } actor) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 20;
        if (partnerId == Guid.Empty || number is < 1 or > 10000 || size is < 1 or > 25) return Results.BadRequest();
        var result = await service.ReadAsync(partnerId, actor.UserId, actor.Subject, actor.Phone, number, size, ct);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> ReadRequests(Guid partnerId, int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(config, "RuntimeEnabled") || !Enabled(config, "RequestReferencesRuntimeEnabled")) return Results.NotFound();
        if (await ReadActor(principal, users, ct) is not { } actor) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 20;
        if (partnerId == Guid.Empty || number is < 1 or > 10000 || size is < 1 or > 25) return Results.BadRequest();
        var result = await service.ReadRequestsAsync(partnerId, actor.UserId, actor.Subject, actor.Phone, number, size, ct);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> ExportSummary(Guid partnerId, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (!Enabled(config, "RuntimeEnabled")) return Results.NotFound();
        if (await ReadActor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partnerId == Guid.Empty) return Results.BadRequest();
        // One exact bank scope, one repeatable snapshot; fail closed above the cap.
        var result = await service.ReadAsync(partnerId, actor.UserId, actor.Subject, actor.Phone, 1, 250, ct, exportSnapshot:true);
        if (result is null) return Results.NotFound();
        if (result.HasMore) return Results.Conflict();
        return Results.Ok(new { scopeId=partnerId, report="bank-plans", rows=result.Items.Select(p=>new [] {
            p.Title, p.Version, p.Scope, p.Status, p.TermMonths.ToString(System.Globalization.CultureInfo.InvariantCulture),
            p.InterestTerms, p.Applications.Sum(x=>x.Count).ToString(System.Globalization.CultureInfo.InvariantCulture) }) });
    }

    private static async Task<IResult> ExportRequests(Guid partnerId, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfBankReadSummary service, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (!Enabled(config, "RuntimeEnabled") || !Enabled(config, "RequestReferencesRuntimeEnabled")) return Results.NotFound();
        if (await ReadActor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partnerId == Guid.Empty) return Results.BadRequest();
        var result = await service.ReadRequestsAsync(partnerId, actor.UserId, actor.Subject, actor.Phone, 1, 10000, ct, exportSnapshot:true);
        if (result is null) return Results.NotFound();
        if (result.HasMore) return Results.Conflict();
        return Results.Ok(new { scopeId=partnerId, report="bank-requests", rows=result.Items.Select(r=>new [] {
            r.PlanTitle, r.Version, r.CreatedAtUtc.ToString("O"), r.Status }) });
    }
}
