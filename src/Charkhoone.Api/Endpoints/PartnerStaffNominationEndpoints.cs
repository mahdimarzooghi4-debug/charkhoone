using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class PartnerStaffNominationEndpoints
{
    public static RouteGroupBuilder MapPartnerStaffNominationEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        Map(route.MapGroup("/banks/{partnerId:guid}/staff-nominations"), CentralPartnerKind.Bank);
        Map(route.MapGroup("/organizations/{partnerId:guid}/staff-nominations"), CentralPartnerKind.Organization);
        return api;
    }

    private static void Map(RouteGroupBuilder route, CentralPartnerKind kind)
    {
        route.MapGet("", (Guid partnerId, int? page, int? pageSize, ClaimsPrincipal principal, IUserIdentityLookup users,
            EfPartnerStaffNominations service, IConfiguration config, CancellationToken ct) =>
            ListAsync(kind, partnerId, page, pageSize, principal, users, service, config, ct));
        route.MapPut("/{nominationId:guid}", (Guid partnerId, Guid nominationId, HttpRequest request,
            ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
            IConfiguration config, TimeProvider time, CancellationToken ct) =>
            NominateAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct));
        route.MapPost("/{nominationId:guid}/cancel", (Guid partnerId, Guid nominationId, HttpRequest request,
            ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
            IConfiguration config, TimeProvider time, CancellationToken ct) =>
            CancelAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct));
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NominationRequest(Guid? UserId);

    private static bool Enabled(CentralPartnerKind kind, IConfiguration config) =>
        config.GetValue<bool>("CentralPartnerDirectory:StaffNominationsEnabled") &&
        config.GetValue<bool>(kind == CentralPartnerKind.Bank
            ? "CentralPartnerDirectory:BanksEnabled" : "CentralPartnerDirectory:OrganizationsEnabled");

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static IResult Invalid() => Results.BadRequest(new { code = "staff_nomination_invalid" });
    private static IResult Result(StaffNominationResult result) => result.Outcome switch
    {
        StaffNominationOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
        StaffNominationOutcome.Existing => Results.Ok(result.Entry),
        StaffNominationOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = "staff_nomination_conflict" })
    };

    private static async Task<IResult> ListAsync(CentralPartnerKind kind, Guid partner, int? page, int? pageSize,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service, IConfiguration config,
        CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (partner == Guid.Empty || number is < 1 or > 10000 || size is < 1 or > 100) return Invalid();
        var rows = await service.ListAsync(kind, partner, (number - 1) * size, size + 1, ct);
        return rows is null ? Results.NotFound() : Results.Ok(new { items = rows.Take(size), page = number, pageSize = size, hasMore = rows.Count > size });
    }

    private static async Task<IResult> NominateAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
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
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(kind, config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Invalid();
        return Result(await service.CancelAsync(kind, partner, nomination, actor, time.GetUtcNow(), ct));
    }
}
