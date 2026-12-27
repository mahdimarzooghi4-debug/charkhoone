using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

public static class PlatformUserEndpoints
{
    public static RouteGroupBuilder MapPlatformUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/admin/users")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);

        users.MapGet("", LegacySearchAsync);
        users.MapGet("/directory", DirectoryAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        users.MapGet("/directory/export", DirectoryExportAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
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
        IConfiguration config, KeycloakAdminUsersClient users, ScopedStaffPhoneEvidence phoneEvidence, CancellationToken ct)
    {
        if (!InternalStaffOperationEndpoints.UserDirectoryRuntimeEnabled(config)) return Results.NotFound();
        if (await phoneEvidence.VerifiedInternalSubjectAsync(principal, ct) is not { } subject ||
            await identity.FindInternalUserIdAsync(subject, ct) is not { } actor) return Results.Forbid();
        var admission = await permissions.ReadAdmissionAsync(actor, subject, InternalStaffOperation.UserDirectoryRead, ct);
        if (admission is null) return Results.NotFound();
        var result = await SearchAsync(search, page, pageSize, users, ct);
        // Revoke/regrant or cancellation during provider I/O invalidates the response.
        if (admission != await permissions.ReadAdmissionAsync(actor, subject, InternalStaffOperation.UserDirectoryRead, ct))
            return Results.NotFound();
        return result;
    }

    private static Task<IResult> LegacySearchAsync(string? search, int? page, int? pageSize, KeycloakAdminUsersClient users, CancellationToken ct) =>
        SearchAsync(search, page, pageSize, users, ct);

    private static Task<IResult> DirectoryAsync(string? search, int? page, int? pageSize, KeycloakAdminUsersClient users,
        ClaimsPrincipal principal, IUserIdentityLookup identity, EfCentralAccountProvisioning provisioning, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        if (pageSize is > 25) return Task.FromResult<IResult>(Results.BadRequest());
        http.Response.Headers["Cache-Control"] = "no-store";
        return SearchAsync(search, page, pageSize, users, ct, principal, identity, provisioning, db,
            config.GetValue<bool>("CentralAccountProvisioning:DirectoryCustomerRoleDisplayEnabled"));
    }

    private static Task<IResult> DirectoryExportAsync(string? search,KeycloakAdminUsersClient users,
        ClaimsPrincipal principal,IUserIdentityLookup identity,EfCentralAccountProvisioning provisioning,CharkhooneDbContext db,
        IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        // Identity provider's single bounded search result. Never stitch unstable pages.
        return SearchAsync(search,1,100,users,ct,principal,identity,provisioning,db,
            config.GetValue<bool>("CentralAccountProvisioning:DirectoryCustomerRoleDisplayEnabled"),exportOnly:true);
    }

    private static async Task<IResult> SearchAsync(
        string? search,
        int? page,
        int? pageSize,
        KeycloakAdminUsersClient users,
        CancellationToken cancellationToken, ClaimsPrincipal? principal = null,
        IUserIdentityLookup? identity = null, EfCentralAccountProvisioning? provisioning = null,
        CharkhooneDbContext? db = null, bool classifyCustomers = false, bool exportOnly = false)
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

        if(exportOnly && result?.HasMore==true)return Results.Conflict();
        if (result is not null && principal is not null && identity is not null && provisioning is not null && db is not null)
        {
            var subject = principal.FindFirstValue("sub");
            if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
            var actor = await identity.FindInternalUserIdAsync(subject, cancellationToken);
            // A customer's editable profile name is not the issuer's verified
            // name. Read only the exact stored OIDC subjects in this page that
            // have no name in the issuer; never join on username, email, or
            // the local database primary key.
            var subjects = result.Items
                .Where(u => string.IsNullOrWhiteSpace(u.FirstName) && string.IsNullOrWhiteSpace(u.LastName)
                    && Guid.TryParseExact(u.Id, "D", out var userId) && userId != Guid.Empty)
                .Select(u => u.Id).Distinct(StringComparer.Ordinal).ToArray();
            var profileNames = subjects.Length == 0
                ? new Dictionary<string, string?>(StringComparer.Ordinal)
                : await db.Users.AsNoTracking()
                    .Where(u => subjects.Contains(u.OidcSubject) && u.PreferredName != null)
                    .Select(u => new { u.OidcSubject, u.PreferredName })
                    .ToDictionaryAsync(u => u.OidcSubject, u => u.PreferredName, StringComparer.Ordinal, cancellationToken);
            var records = new Dictionary<string, CentralAccountProvisioningEntry?>(StringComparer.Ordinal);
            foreach (var user in result.Items)
                if (Guid.TryParse(user.Id, out var key) && key != Guid.Empty && !records.ContainsKey(user.Id))
                    records[user.Id] = await provisioning.FindForSubjectAsync(key, cancellationToken);
            var verifiedKinds = classifyCustomers ? await users.ReadVerifiedDirectoryAccountKindsAsync(
                records.Where(row => row.Value is null && row.Key != subject).Select(row => row.Key), cancellationToken, exportOnly)
                : new Dictionary<string,string>(StringComparer.Ordinal);
            var items = new List<object>();
            var reportRows = new List<string[]>();
            foreach (var user in result.Items)
            {
                var valid = Guid.TryParse(user.Id, out var id) && id != Guid.Empty;
                var current = string.Equals(subject, user.Id, StringComparison.OrdinalIgnoreCase);
                var record = valid && records.TryGetValue(user.Id, out var existing) ? existing : null;
                if (valid && record is null && verifiedKinds.ContainsKey(user.Id))
                    record = await provisioning.FindForSubjectAsync(id, cancellationToken);
                var restricted = !user.Enabled && (record is not null ||
                    await provisioning.IsReservedUsernameAsync(user.Username, cancellationToken));
                var profileName = valid && string.IsNullOrWhiteSpace(user.FirstName) && string.IsNullOrWhiteSpace(user.LastName)
                    && profileNames.TryGetValue(user.Id, out var storedName) ? storedName : null;
                if(exportOnly){
                    var accountMask=user.Username.Length>4?"••••"+user.Username[^4..]:"••••";
                    reportRows.Add(new[]{user.FirstName??"",user.LastName??"",profileName??"",accountMask,
                        current?"current":record is {State:"created"}?(record.Category??""):record is null&&verifiedKinds.TryGetValue(user.Id,out var role)?role:"",
                        user.Enabled?"active":"inactive",user.CreatedTimestamp?.ToString(System.Globalization.CultureInfo.InvariantCulture)??""});
                    continue;
                }
                items.Add(new { user.Id, user.Username, user.Email, user.FirstName, user.LastName, profileName,
                    user.Enabled, user.EmailVerified, user.CreatedTimestamp, isCurrent = current,
                    provisioningCategory = record?.State == "created" ? record.Category : null,
                    isCustomer = record is null && !current && verifiedKinds.GetValueOrDefault(user.Id) == "customer",
                    isPlatformAdmin = record is null && !current && verifiedKinds.GetValueOrDefault(user.Id) == "platform-admin",
                    provisioningId = record is not null && record.ActorId == actor ? (Guid?)record.Id : null,
                    enabledAction = !valid || current ? "none" : restricted ? "onboarding" : user.Enabled ? "disable" : "enable" });
            }
            if(exportOnly)return Results.Ok(new{scopeId="admin",report="admin-users",rows=reportRows});
            return Results.Ok(new { items, result.Page, result.PageSize, result.HasMore });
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
