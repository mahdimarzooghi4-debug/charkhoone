using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class InternalStaffRegistryEndpoints
{
    public static RouteGroupBuilder MapInternalStaffRegistryEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/users/{subject:guid}/internal-identity", ReadBindingAsync);
        route.MapPut("/users/{subject:guid}/internal-identity", BindAsync);
        route.MapGet("/internal-staff/nomination", ListAsync);
        route.MapPut("/internal-staff/nomination/{id:guid}", NominateAsync);
        route.MapPost("/internal-staff/nomination/{id:guid}/cancel", CancelAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record StaffRequest(Guid? UserId);

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static bool Empty(HttpRequest request) =>
        request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == false;

    private static IResult Result(InternalStaffResult result) => result.Outcome switch
    {
        NominationOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
        NominationOutcome.Existing => Results.Ok(result.Entry),
        NominationOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = "internal_staff_nomination_conflict" })
    };

    private static async Task<IResult> ReadBindingAsync(Guid subject, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffRegistry registry, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("InternalStaffRegistry:IdentityBindingEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (subject == Guid.Empty) return Results.BadRequest();
        var id = await registry.FindIdentityAsync(subject.ToString("D"), ct);
        return id == Guid.Empty ? Results.NotFound() : Results.Ok(new { userId = id });
    }

    private static async Task<IResult> BindAsync(Guid subject, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffRegistry registry, KeycloakAdminUsersClient keycloak, EfCentralAccountProvisioning provisioning,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("InternalStaffRegistry:IdentityBindingEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (subject == Guid.Empty || !Empty(request)) return Results.BadRequest();
        if (await provisioning.IsProvisionedSubjectAsync(subject, ct) &&
            !await provisioning.IsActivatedSubjectAsync(subject, ct))
            return Results.Conflict(new { code = "verified_staff_onboarding_required" });
        var canonical = subject.ToString("D");
        // Bind only against the same explicitly configured HTTPS issuer realm.
        if (!Uri.TryCreate(config["Authentication:Authority"], UriKind.Absolute, out var authority) ||
            authority.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(authority.UserInfo) || !string.IsNullOrEmpty(authority.Query) ||
            !string.IsNullOrEmpty(authority.Fragment) ||
            string.IsNullOrWhiteSpace(config["KeycloakAdmin:Realm"]) ||
            !string.Equals(authority.AbsolutePath.TrimEnd('/'),
                $"/realms/{config["KeycloakAdmin:Realm"]?.Trim()}", StringComparison.Ordinal))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        var state = await keycloak.ReadAccountStateAsync(canonical, ct);
        if (state == KeycloakAccountState.Unavailable) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (state == KeycloakAccountState.Missing) return Results.NotFound();
        if (state != KeycloakAccountState.Enabled) return Results.Conflict(new { code = "identity_account_disabled" });
        var id = await registry.BindIdentityAsync(canonical, actor, time.GetUtcNow(), ct);
        return Results.Ok(new { userId = id });
    }

    private static async Task<IResult> ListAsync(int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffRegistry registry, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("InternalStaffRegistry:NominationsEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (number is < 1 or > 10000 || size is < 1 or > 100) return Results.BadRequest();
        var rows = await registry.ListAsync((number - 1) * size, size + 1, ct);
        return Results.Ok(new { items = rows.Take(size), page = number, pageSize = size, hasMore = rows.Count > size });
    }

    private static async Task<IResult> NominateAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffRegistry registry, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("InternalStaffRegistry:NominationsEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || !request.HasJsonContentType()) return Results.BadRequest();
        StaffRequest? input;
        try { input = await request.ReadFromJsonAsync<StaffRequest>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input?.UserId is not { } target || target == Guid.Empty || target == actor) return Results.BadRequest();
        return Result(await registry.NominateAsync(id, target, actor, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> CancelAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffRegistry registry, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("InternalStaffRegistry:NominationsEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || !Empty(request)) return Results.BadRequest();
        return Result(await registry.CancelAsync(id, actor, time.GetUtcNow(), ct));
    }
}
