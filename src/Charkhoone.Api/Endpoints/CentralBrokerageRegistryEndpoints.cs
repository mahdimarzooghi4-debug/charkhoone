using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Brokerages;

namespace Charkhoone.Api.Endpoints;

public static class CentralBrokerageRegistryEndpoints
{
    public static RouteGroupBuilder MapCentralBrokerageRegistryEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin/brokerages")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("", ListAsync);
        route.MapPut("/{brokerageId:guid}", RegisterAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RegisterBrokerageRequest(string? Name);

    private static async Task<IResult> ListAsync(int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralBrokerageRegistry registry, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (number is < 1 or > 10000 || size is < 1 or > 100)
            return Results.BadRequest(new { code = "brokerage_pagination_invalid" });
        var rows = await registry.ListAsync((number - 1) * size, size + 1, ct);
        return Results.Ok(new { items = rows.Take(size), page = number, pageSize = size, hasMore = rows.Count > size });
    }

    private static async Task<IResult> RegisterAsync(Guid brokerageId, HttpRequest httpRequest,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        // Handle strict JSON parsing here so malformed or unknown input is a
        // client error even when the host enables ThrowOnBadRequest.
        if (!httpRequest.HasJsonContentType())
            return Results.BadRequest(new { code = "brokerage_registration_invalid" });
        RegisterBrokerageRequest? request;
        try
        {
            request = await httpRequest.ReadFromJsonAsync<RegisterBrokerageRequest>(ct);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new { code = "brokerage_registration_invalid" });
        }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status400BadRequest)
        {
            return Results.BadRequest(new { code = "brokerage_registration_invalid" });
        }
        var name = request?.Name?.Trim();
        if (brokerageId == Guid.Empty || string.IsNullOrWhiteSpace(name) || name.Length > 120 || name.Any(char.IsControl))
            return Results.BadRequest(new { code = "brokerage_registration_invalid" });

        var result = await registry.RegisterAsync(brokerageId, name, actor, time.GetUtcNow(), ct);
        return result.Outcome switch
        {
            CentralBrokerageRegistrationOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
            CentralBrokerageRegistrationOutcome.Existing => Results.Ok(result.Entry),
            _ => Results.Conflict(new { code = "brokerage_registration_conflict" })
        };
    }

    private static Task<Guid?> ResolveActorAsync(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct)
            : Task.FromResult<Guid?>(null);
}
