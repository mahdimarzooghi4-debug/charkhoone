using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class PartnerManagerNominationEndpoints
{
    public static RouteGroupBuilder MapPartnerManagerNominationEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        Map(route.MapGroup("/banks/{partnerId:guid}/manager-nominations"), CentralPartnerKind.Bank);
        Map(route.MapGroup("/organizations/{partnerId:guid}/manager-nominations"), CentralPartnerKind.Organization);
        return api;
    }

    private static void Map(RouteGroupBuilder route, CentralPartnerKind kind)
    {
        route.MapGet("/current", (Guid partnerId, ClaimsPrincipal principal, IUserIdentityLookup users,
            EfPartnerManagerNominations service, IConfiguration config, CancellationToken ct) =>
            CurrentAsync(kind, partnerId, principal, users, service, config, ct));
        route.MapPut("/{nominationId:guid}", (Guid partnerId, Guid nominationId, HttpRequest request,
            ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerManagerNominations service,
            IConfiguration config, TimeProvider time, CancellationToken ct) =>
            NominateAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct));
        route.MapPost("/{nominationId:guid}/cancel", (Guid partnerId, Guid nominationId, HttpRequest request,
            ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerManagerNominations service,
            IConfiguration config, TimeProvider time, CancellationToken ct) =>
            CancelAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct));
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NominationRequest(Guid? UserId);

    private static bool Enabled(CentralPartnerKind kind, IConfiguration config) =>
        config.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled") &&
        config.GetValue<bool>(kind == CentralPartnerKind.Bank
            ? "CentralPartnerDirectory:BanksEnabled" : "CentralPartnerDirectory:OrganizationsEnabled");

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static IResult Invalid() => Results.BadRequest(new { code = "manager_nomination_invalid" });
    private static IResult Result(NominationResult result) => result.Outcome switch
    {
        NominationOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
        NominationOutcome.Existing => Results.Ok(result.Entry),
        NominationOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = "manager_nomination_conflict" })
    };

    private static async Task<IResult> CurrentAsync(CentralPartnerKind kind, Guid partner, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfPartnerManagerNominations service, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (partner == Guid.Empty) return Invalid();
        var entry = await service.CurrentAsync(kind, partner, ct);
        return entry is null ? Results.NotFound() : Results.Ok(entry);
    }

    private static async Task<IResult> NominateAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerManagerNominations service,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (!request.HasJsonContentType()) return Invalid();
        NominationRequest? input;
        try { input = await request.ReadFromJsonAsync<NominationRequest>(ct); }
        catch (JsonException) { return Invalid(); }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status400BadRequest) { return Invalid(); }
        if (partner == Guid.Empty || nomination == Guid.Empty || input?.UserId is not { } target ||
            target == Guid.Empty || target == actor) return Invalid();
        return Result(await service.NominateAsync(kind, partner, nomination, target, actor, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> CancelAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerManagerNominations service,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Invalid();
        return Result(await service.CancelAsync(kind, partner, nomination, actor, time.GetUtcNow(), ct));
    }
}
