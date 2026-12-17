using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Endpoints;

public static class PlatformUserEndpoints
{
    public static RouteGroupBuilder MapPlatformUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/admin/users")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);

        users.MapGet("", SearchAsync);
        users.MapGet("/{userId:guid}/protection-evidence", ReadProtectionEvidenceAsync)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        users.MapPost("", () => Results.Conflict(new { code = "scoped_account_provisioning_required" }))
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        users.MapPatch("/{userId:guid}/enabled", SetEnabledAsync)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);

        api.MapGet("/internal-staff/operations/users", StaffSearchAsync)
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        api.MapPost("/internal-staff/operations/users/create", () => Results.NotFound())
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        return api;
    }

    private static async Task<IResult> ReadProtectionEvidenceAsync(Guid userId, IConfiguration config,
        KeycloakAdminUsersClient users, CancellationToken ct)
    {
        if (!config.GetValue<bool>("InternalStaffRegistry:AccountProtectionEvidenceEnabled"))
            return Results.NotFound();
        if (userId == Guid.Empty) return Results.BadRequest();
        var evidence = await users.ReadAccountProtectionEvidenceAsync(userId.ToString("D"), ct);
        return evidence switch
        {
            KeycloakAccountProtectionEvidence.Missing => Results.NotFound(),
            KeycloakAccountProtectionEvidence.Unavailable => IdentityUnavailable(),
            KeycloakAccountProtectionEvidence.ProtectedRoleObserved =>
                Results.Ok(new { evidence = "protected_role_observed", delegatedMutationAuthorized = false }),
            _ => Results.Ok(new { evidence = "unclassified", delegatedMutationAuthorized = false })
        };
    }

    private static async Task<IResult> StaffSearchAsync(string? search, int? page, int? pageSize,
        ClaimsPrincipal principal, IUserIdentityLookup identity, EfInternalStaffOperations permissions,
        IConfiguration config, KeycloakAdminUsersClient users, CancellationToken ct)
    {
        if (!InternalStaffOperationEndpoints.UserDirectoryRuntimeEnabled(config)) return Results.NotFound();
        if (principal.Identity?.IsAuthenticated != true ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(principal.FindFirstValue("phone_number")) ||
            principal.FindFirstValue("sub") is not { Length: > 0 } subject ||
            await identity.FindInternalUserIdAsync(subject, ct) is not { } actor) return Results.Forbid();
        var admission = await permissions.ReadAdmissionAsync(actor, subject, InternalStaffOperation.UserDirectoryRead, ct);
        if (admission is null) return Results.NotFound();
        var result = await SearchAsync(search, page, pageSize, users, ct);
        // Revoke/regrant or cancellation during provider I/O invalidates the response.
        if (admission != await permissions.ReadAdmissionAsync(actor, subject, InternalStaffOperation.UserDirectoryRead, ct))
            return Results.NotFound();
        return result;
    }

    private static async Task<IResult> SearchAsync(
        string? search,
        int? page,
        int? pageSize,
        KeycloakAdminUsersClient users,
        CancellationToken cancellationToken)
    {
        var term = search?.Trim();
        if (term?.Length > 120)
        {
            return Results.BadRequest(new { code = "user_search_too_long" });
        }

        var normalizedPage = page is null or <= 0 ? 1 : page.Value;
        var normalizedPageSize = pageSize is null or <= 0 ? 25 : pageSize.Value;
        if (normalizedPage > 1_000_000 || normalizedPageSize > 100)
        {
            return Results.BadRequest(new { code = "user_pagination_invalid" });
        }

        KeycloakUserSearchResult? result;
        try
        {
            result = await users.SearchAsync(term, normalizedPage, normalizedPageSize, cancellationToken);
        }
        catch (HttpRequestException)
        {
            return IdentityUnavailable();
        }
        catch (JsonException)
        {
            return IdentityUnavailable();
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return IdentityUnavailable();
        }

        return result is null
            ? Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Keycloak user administration is not configured or available.",
                extensions: new Dictionary<string, object?> { ["code"] = "identity_admin_unavailable" })
            : Results.Ok(result);
    }

    private static async Task<IResult> SetEnabledAsync(
        Guid userId,
        HttpRequest request,
        ClaimsPrincipal principal,
        KeycloakAdminUsersClient users,
        EfCentralAccountProvisioning provisioning,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject))
        {
            return Results.Unauthorized();
        }

        if (userId == Guid.Empty || !request.HasJsonContentType()) return Results.BadRequest();
        SetPlatformUserEnabledRequest? input;
        try { input = await request.ReadFromJsonAsync<SetPlatformUserEnabledRequest>(cancellationToken); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input?.Enabled is not { } enabled) return Results.BadRequest(new { code = "user_enabled_value_invalid" });

        if (!enabled && string.Equals(subject, userId.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { code = "cannot_disable_current_operator" });
        }

        if (enabled && await provisioning.IsProvisionedSubjectAsync(userId, cancellationToken))
            return Results.Conflict(new { code = "verified_staff_onboarding_required" });

        KeycloakUserMutationResult result;
        try
        {
            result = await users.SetEnabledAsync(userId.ToString("D"), enabled, cancellationToken, provisioning.IsReservedUsernameAsync);
        }
        catch (HttpRequestException)
        {
            return IdentityUnavailable();
        }
        catch (JsonException)
        {
            return IdentityUnavailable();
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return IdentityUnavailable();
        }
        loggerFactory.CreateLogger("PlatformUserAdministration").LogInformation(
            "User administration enabled state changed by {ActorSubject} for {TargetUserId} to {Enabled}; outcome {Outcome}",
            subject,
            userId,
            enabled,
            result);

        return result switch
        {
            KeycloakUserMutationResult.Succeeded => Results.NoContent(),
            KeycloakUserMutationResult.NotFound => Results.NotFound(new { code = "identity_user_not_found" }),
            KeycloakUserMutationResult.Conflict => Results.Conflict(new { code = "verified_staff_onboarding_required" }),
            _ => IdentityUnavailable(),
        };
    }

    private static IResult IdentityUnavailable() => Results.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Keycloak user administration is not configured or available.",
        extensions: new Dictionary<string, object?> { ["code"] = "identity_admin_unavailable" });

}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetPlatformUserEnabledRequest(bool? Enabled);
