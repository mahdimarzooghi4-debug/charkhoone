using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Api.Identity;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Brokerages;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class CentralBrokerageRegistryEndpoints
{
    public static RouteGroupBuilder MapCentralBrokerageRegistryEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin/brokerages")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("", ListAsync);
        route.MapGet("/{brokerageId:guid}/people", ReadPeopleAsync);
        route.MapPut("/{brokerageId:guid}", RegisterAsync);
        route.MapDelete("/{brokerageId:guid}", DeleteAsync);
        route.MapPut("/{brokerageId:guid}/initial-manager/{userId:guid}", PrepareInitialManagerAsync);
        route.MapPut("/{brokerageId:guid}/eligible-staff/{userId:guid}", PreclearStaffAsync);
        route.MapGet("/{brokerageId:guid}/initial-manager/{userId:guid}/account-state", ReadManagerAccountStateAsync);
        route.MapGet("/{brokerageId:guid}/initial-manager/{userId:guid}/role-state", ReadManagerRoleStateAsync);
        route.MapPost("/{brokerageId:guid}/managers/{userId:guid}/revoke", RevokeManagerAsync);
        route.MapPost("/{brokerageId:guid}/suspend", SuspendAsync);
        route.MapPost("/{brokerageId:guid}/initial-manager/{userId:guid}/authorize-activation", AuthorizeInitialActivationAsync);
        api.MapGet("/brokerages/initial-activation/pending", ListPendingInitialActivationAsync).RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        api.MapPost("/brokerages/{brokerageId:guid}/initial-activation/confirm", ConfirmInitialActivationAsync)
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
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

    private static async Task<IResult> ReadPeopleAsync(Guid brokerageId, int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralBrokerageRegistry registry, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (brokerageId == Guid.Empty || number is < 1 or > 10000 || size is < 1 or > 100)
            return Results.BadRequest();
        var result = await registry.ReadPeopleAsync(brokerageId, (number - 1) * size, size + 1, ct);
        return result is null ? Results.NotFound() : Results.Ok(new
        {
            partner = result.Partner, items = result.Items.Take(size), page = number, pageSize = size,
            hasMore = result.Items.Count > size, activationUserId = result.ActivationUserId,
            activationState = result.ActivationState
        });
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

    private static Task<IResult> PrepareInitialManagerAsync(Guid brokerageId, Guid userId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, CancellationToken ct) =>
        PrepareMembershipAsync(brokerageId, userId, request, principal, users, registry, config, time, true, ct);

    private static Task<IResult> PreclearStaffAsync(Guid brokerageId, Guid userId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, CancellationToken ct) =>
        PrepareMembershipAsync(brokerageId, userId, request, principal, users, registry, config, time, false, ct);

    private static async Task<IResult> PrepareMembershipAsync(Guid brokerageId, Guid userId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, bool initialManager, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        if (brokerageId == Guid.Empty || userId == Guid.Empty || userId == actor ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest(new { code = "brokerage_membership_input_invalid" });

        var result = await registry.PrepareMembershipAsync(brokerageId, userId, actor, initialManager,
            time.GetUtcNow(), ct);
        return result.Outcome switch
        {
            CentralBrokerageMembershipOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
            CentralBrokerageMembershipOutcome.Existing => Results.Ok(result.Entry),
            CentralBrokerageMembershipOutcome.NotFound => Results.NotFound(new { code = "brokerage_membership_target_not_found" }),
            _ => Results.Conflict(new { code = "brokerage_membership_conflict" })
        };
    }

    private static async Task<IResult> ReadManagerAccountStateAsync(Guid brokerageId, Guid userId,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        KeycloakAdminUsersClient keycloak, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        if (brokerageId == Guid.Empty || userId == Guid.Empty)
            return Results.BadRequest(new { code = "brokerage_membership_input_invalid" });

        var subject = await registry.FindPreparedManagerSubjectAsync(brokerageId, userId, ct);
        if (subject is null)
            return Results.NotFound(new { code = "brokerage_membership_target_not_found" });
        var state = await keycloak.ReadAccountStateAsync(subject, ct);
        return state switch
        {
            KeycloakAccountState.Enabled => Results.Ok(new { accountState = "enabled" }),
            KeycloakAccountState.Disabled => Results.Ok(new { accountState = "disabled" }),
            KeycloakAccountState.Missing => Results.Ok(new { accountState = "missing" }),
            _ => Results.Json(new { code = "identity_account_state_unavailable" },
                statusCode: StatusCodes.Status503ServiceUnavailable)
        };
    }

    private static async Task<IResult> ReadManagerRoleStateAsync(Guid brokerageId, Guid userId,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        KeycloakAdminUsersClient keycloak, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        if (brokerageId == Guid.Empty || userId == Guid.Empty)
            return Results.BadRequest(new { code = "brokerage_membership_input_invalid" });
        var subject = await registry.FindPreparedManagerSubjectAsync(brokerageId, userId, ct);
        if (subject is null)
            return Results.NotFound(new { code = "brokerage_membership_target_not_found" });
        var state = await keycloak.ReadBrokerageManagerRoleStateAsync(subject, ct);
        return state switch
        {
            KeycloakBrokerageManagerRoleState.Assigned => Results.Ok(new { roleState = "assigned" }),
            KeycloakBrokerageManagerRoleState.NotAssigned => Results.Ok(new { roleState = "not_assigned" }),
            _ => Results.Json(new { code = "identity_role_state_unavailable" },
                statusCode: StatusCodes.Status503ServiceUnavailable)
        };
    }

    private static async Task<IResult> RevokeManagerAsync(Guid brokerageId, Guid userId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        if (brokerageId == Guid.Empty || userId == Guid.Empty || userId == actor ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest(new { code = "brokerage_membership_input_invalid" });

        return await registry.RevokeManagerAsync(brokerageId, userId, actor, time.GetUtcNow(), ct)
            ? Results.NoContent()
            : Results.NotFound(new { code = "brokerage_membership_target_not_found" });
    }

    private static async Task<IResult> SuspendAsync(Guid brokerageId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralBrokerageRegistry:Enabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        if (brokerageId == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest(new { code = "brokerage_registration_invalid" });

        return await registry.SuspendAsync(brokerageId, actor, time.GetUtcNow(), ct)
            ? Results.NoContent()
            : Results.NotFound(new { code = "brokerage_not_found" });
    }

    private static bool InitialActivationEnabled(IConfiguration config) =>
        config.GetValue<bool>("CentralBrokerageRegistry:Enabled") &&
        config.GetValue<bool>("CentralBrokerageRegistry:InitialActivationEnabled");

    private static async Task<IResult> AuthorizeInitialActivationAsync(Guid brokerageId, Guid userId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!InitialActivationEnabled(config)) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        if (brokerageId == Guid.Empty || userId == Guid.Empty || userId == actor ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest(new { code = "brokerage_membership_input_invalid" });
        var result = await registry.AuthorizeInitialActivationAsync(brokerageId, userId, actor, time.GetUtcNow(), ct);
        return ActivationResult(result);
    }

    // Read-only lookup for the authenticated manager's own pending, centrally approved appointment.
    // The existing POST still rechecks provider state, role, phone, exact pending record and transaction eligibility.
    private static async Task<IResult> ListPendingInitialActivationAsync(ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralBrokerageRegistry registry, IConfiguration config,
        HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        if (!InitialActivationEnabled(config)) return Results.NotFound();
        if (principal.Identity?.IsAuthenticated != true ||
            !principal.Claims.Any(c => c.Type == BrokerageStaffEndpoints.ApplicationRolesClaim &&
                c.Value == BrokerageStaffEndpoints.ManagerClaim) ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(principal.FindFirstValue("phone_number")) ||
            principal.FindFirstValue("sub") is not { Length: > 0 } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } target) return Results.Forbid();
        var rows = await registry.ListPendingInitialActivationAsync(target, subject, ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ConfirmInitialActivationAsync(Guid brokerageId, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfCentralBrokerageRegistry registry,
        KeycloakAdminUsersClient keycloak, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!InitialActivationEnabled(config)) return Results.NotFound();
        if (brokerageId == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest(new { code = "brokerage_membership_input_invalid" });
        if (principal.Identity?.IsAuthenticated != true ||
            !principal.Claims.Any(c => c.Type == BrokerageStaffEndpoints.ApplicationRolesClaim &&
                c.Value == BrokerageStaffEndpoints.ManagerClaim) ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(principal.FindFirstValue("phone_number")) ||
            principal.FindFirstValue("sub") is not { Length: > 0 } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } target)
            return Results.Forbid();

        if (!await registry.HasPendingInitialActivationAsync(brokerageId, target, subject, ct))
            return Results.NotFound(new { code = "brokerage_initial_activation_not_found" });
        var account = await keycloak.ReadAccountStateAsync(subject, ct);
        if (account == KeycloakAccountState.Unavailable)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (account != KeycloakAccountState.Enabled) return Results.Forbid();
        var role = await keycloak.ReadBrokerageManagerRoleStateAsync(subject, ct);
        if (role == KeycloakBrokerageManagerRoleState.Unavailable)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (role != KeycloakBrokerageManagerRoleState.Assigned) return Results.Forbid();

        return ActivationResult(await registry.ConfirmInitialActivationAsync(brokerageId, target, subject, time.GetUtcNow(), ct));
    }

    private static IResult ActivationResult(InitialActivationOutcome result) => result switch
    {
        InitialActivationOutcome.Applied or InitialActivationOutcome.Existing => Results.NoContent(),
        InitialActivationOutcome.NotFound => Results.NotFound(new { code = "brokerage_initial_activation_not_found" }),
        _ => Results.Conflict(new { code = "brokerage_initial_activation_conflict" })
    };

    private static Task<Guid?> ResolveActorAsync(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct)
            : Task.FromResult<Guid?>(null);

    private static Task<IResult> DeleteAsync(Guid brokerageId, ClaimsPrincipal principal, IUserIdentityLookup users,
        CharkhooneDbContext db, IConfiguration config, CancellationToken ct) =>
        CentralPartnerDirectoryEndpoints.DeleteAsync("brokerages", "CentralBrokerageRegistry:Enabled", brokerageId, principal, users, db, config, ct);
}
