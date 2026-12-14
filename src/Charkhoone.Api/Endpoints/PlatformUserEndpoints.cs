using System.ComponentModel.DataAnnotations;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;

namespace Charkhoone.Api.Endpoints;

public static partial class PlatformUserEndpoints
{
    public static RouteGroupBuilder MapPlatformUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/admin/users")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);

        users.MapGet("", SearchAsync);
        users.MapPost("", CreateAsync)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        users.MapPatch("/{userId:guid}/enabled", SetEnabledAsync)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);

        return api;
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

    private static async Task<IResult> CreateAsync(
        CreatePlatformUserRequest request,
        ClaimsPrincipal principal,
        KeycloakAdminUsersClient users,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var username = request.Username?.Trim();
        var email = request.Email?.Trim();
        var firstName = request.FirstName?.Trim();
        var lastName = request.LastName?.Trim();

        if (username is null || !ValidUsername().IsMatch(username))
        {
            return Results.BadRequest(new { code = "user_username_invalid" });
        }

        if (!string.IsNullOrEmpty(email) &&
            (email.Length > 254 || !new EmailAddressAttribute().IsValid(email)))
        {
            return Results.BadRequest(new { code = "user_email_invalid" });
        }

        if (firstName?.Length > 100 || lastName?.Length > 100)
        {
            return Results.BadRequest(new { code = "user_name_too_long" });
        }

        KeycloakUserMutationResult result;
        try
        {
            result = await users.CreateAsync(
                new CreateKeycloakUserRequest(username, email, firstName, lastName),
                cancellationToken);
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
        var actor = principal.FindFirst("sub")?.Value ?? "unknown";
        loggerFactory.CreateLogger("PlatformUserAdministration").LogInformation(
            "User administration create action by {ActorSubject} for {Username} returned {Outcome}",
            actor,
            username,
            result);

        return result switch
        {
            KeycloakUserMutationResult.Succeeded => Results.Json(
                new { username, requiresPasswordSetup = true },
                statusCode: StatusCodes.Status201Created),
            KeycloakUserMutationResult.Conflict => Results.Conflict(new { code = "user_username_conflict" }),
            KeycloakUserMutationResult.NotConfigured => IdentityUnavailable(),
            _ => IdentityUnavailable(),
        };
    }

    private static async Task<IResult> SetEnabledAsync(
        Guid userId,
        SetPlatformUserEnabledRequest request,
        ClaimsPrincipal principal,
        KeycloakAdminUsersClient users,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject))
        {
            return Results.Unauthorized();
        }

        if (!request.Enabled && string.Equals(subject, userId.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            return Results.Conflict(new { code = "cannot_disable_current_operator" });
        }

        KeycloakUserMutationResult result;
        try
        {
            result = await users.SetEnabledAsync(userId.ToString("D"), request.Enabled, cancellationToken);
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
            request.Enabled,
            result);

        return result switch
        {
            KeycloakUserMutationResult.Succeeded => Results.NoContent(),
            KeycloakUserMutationResult.NotFound => Results.NotFound(new { code = "identity_user_not_found" }),
            _ => IdentityUnavailable(),
        };
    }

    private static IResult IdentityUnavailable() => Results.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Keycloak user administration is not configured or available.",
        extensions: new Dictionary<string, object?> { ["code"] = "identity_admin_unavailable" });

    [GeneratedRegex("^[A-Za-z0-9._@+\\-]{3,120}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidUsername();
}

public sealed record CreatePlatformUserRequest(
    string? Username,
    string? Email,
    string? FirstName,
    string? LastName);

public sealed record SetPlatformUserEnabledRequest(bool Enabled);
