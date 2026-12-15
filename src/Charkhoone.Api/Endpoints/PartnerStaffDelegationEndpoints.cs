using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class PartnerStaffDelegationEndpoints
{
    public static RouteGroupBuilder MapPartnerStaffDelegationEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        Map(route.MapGroup("/banks/{partnerId:guid}/manager-nominations/{nominationId:guid}/staff-delegation"), CentralPartnerKind.Bank);
        Map(route.MapGroup("/organizations/{partnerId:guid}/manager-nominations/{nominationId:guid}/staff-delegation"), CentralPartnerKind.Organization);
        return api;
    }

    private static void Map(RouteGroupBuilder route, CentralPartnerKind kind)
    {
        route.MapPut("", (Guid partnerId, Guid nominationId, HttpRequest request, ClaimsPrincipal principal,
            IUserIdentityLookup users, EfPartnerStaffDelegations service, IConfiguration config, TimeProvider time, CancellationToken ct) =>
            AuthorizeAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct));
        route.MapGet("", (Guid partnerId, Guid nominationId, ClaimsPrincipal principal,
            IUserIdentityLookup users, EfPartnerStaffDelegations service, IConfiguration config, CancellationToken ct) =>
            ReadAsync(kind, partnerId, nominationId, principal, users, service, config, ct));
        route.MapPost("/revoke", (Guid partnerId, Guid nominationId, HttpRequest request, ClaimsPrincipal principal,
            IUserIdentityLookup users, EfPartnerStaffDelegations service, IConfiguration config, TimeProvider time, CancellationToken ct) =>
            RevokeAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct));
    }

    internal static bool Enabled(CentralPartnerKind kind, IConfiguration config) =>
        config.GetValue<bool>("CentralPartnerDirectory:StaffDelegationsEnabled") &&
        config.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled") &&
        config.GetValue<bool>("CentralPartnerDirectory:StaffNominationsEnabled") &&
        config.GetValue<bool>(kind == CentralPartnerKind.Bank
            ? "CentralPartnerDirectory:BanksEnabled" : "CentralPartnerDirectory:OrganizationsEnabled");

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PermissionRequest(bool? CanList, bool? CanNominate, bool? CanCancel);

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static IResult Result(NominationOutcome outcome) => outcome switch
    {
        NominationOutcome.Created or NominationOutcome.Existing => Results.NoContent(),
        NominationOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = "staff_delegation_conflict" })
    };

    private static async Task<IResult> AuthorizeAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffDelegations service,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty || !request.HasJsonContentType()) return Results.BadRequest();
        PermissionRequest? input;
        try { input = await request.ReadFromJsonAsync<PermissionRequest>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input?.CanList is not { } list || input.CanNominate is not { } nominate || input.CanCancel is not { } cancel ||
            (!list && !nominate && !cancel)) return Results.BadRequest();
        return Result(await service.AuthorizeAsync(kind, partner, nomination, new(list, nominate, cancel), actor, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> ReadAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffDelegations service, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty) return Results.BadRequest();
        var entry = await service.ReadAsync(kind, partner, nomination, ct);
        return entry is null ? Results.NotFound() : Results.Ok(entry);
    }

    private static async Task<IResult> RevokeAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffDelegations service,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Results.BadRequest();
        return Result(await service.RevokeAsync(kind, partner, nomination, actor, time.GetUtcNow(), ct));
    }
}
